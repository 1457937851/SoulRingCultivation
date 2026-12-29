using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ================================================================================================
    // M8-05a 魂技工坊面板骨架（D17：左目录右编辑双栏 + 效果块横向卡片流，线性只读）。
    // 独立模态（UiModalStack + 动态 sortingOrder，PhantomChoicePanel 先例）：
    //   · 入口 = 角色页「技能」子页签右上角「魂技工坊」按钮（CraftingTabHost.BuildCharViews 挂接，additive）；
    //   · Esc 关闭 / 背包隐藏关闭（HideIfOpen）/ 栈干净（UiModalStack.Open(id, Close) 契约）。
    // 本片只立布局 + 只读结构可视化：
    //   · 左栏 = 八类筛选索引（全部+8类计数）+ 搜索框 + 模板列表（预览卡：名称/预览描述/预算分/类别色块）；
    //   · 右栏 = 选中模板效果块横向卡片流（瞄准→投送→效果块→钩子→相位）+ 三档披露壳 + 基础档 5 旋钮预览。
    // 不做（b/c/d 片）：零件参数编辑/试跑、自动描述生成、瞄准反馈预览、GrantFromRing 融入、服务器同步。
    // 铁律：除按钮 targetGraphic/遮罩/输入框/滚动遮罩外，所有 Graphic raycastTarget=false。
    // ================================================================================================
    public static class SkillForgePanel
    {
        public const string ModalId = UiModalIds.SkillForge;

        private const float PanelW = 920f;
        // R1d C01：640 → 712。参数面板视口由 150 抬到 ParamPanelViewportHeight(222)，下方
        // LintText/试放结果区/Budget/描述整栈顺延 +72，面板底部 4px 内边距保持不变（708+4=712）。
        // UX 批 D-24（2026-12-15）：lint 外框 48→72（视口 40→64）、右栏下栈 +24 ⇒ 736；
        // UX 批 D-32（P5=A）：预算行改换行并预留最坏 3 行 54f（18→54，+36）⇒ 772（最底 768+4=772，4px 底边距不变）。
        // 左栏模板列表高度与右下预览卡锚点都按 PanelH 推导（见 BuildLeftColumn/BuildPreviewCard），自动跟随，无新增硬编码。
        private const float PanelH = 772f;
        private const float LeftX = 16f;
        private const float LeftW = 280f;
        private const float RightX = 316f;
        private const float RightW = 588f;

        // --------------------------------------------------------------------------------------------
        // R1d C01：参数面板视口高度核算常量（单一真源；xUnit 源码锁 + 算术锁，见 tests/SkillForgePanelViewportEmptyStateTests.cs）
        // 口径来源：DdUiKit.NativeScrollBox —— 行与行之间 spacing = ParamPanelRowSpacing(4)，内容布局上下
        // padding = ParamPanelVerticalInset(4)，viewport 相对滚动框上下各内缩 4（DdUiKit.cs viewport.offsetMin
        // (4,4) / offsetMax(-13,-4)）。行高取 BuildControlRow 的 rowH(26)。
        // 所需行数 7 = 27a 武魂常驻行(1，RebuildParamPanel 任何分支前先渲染 wuhun_id) + 基础档 6 旋钮
        // （SkillForgeFieldControls.BasicKnobs，xUnit 用它算行数，不在本文件里另立一份「7」）：
        //   内容高 = 4 + 4 + 7*26 + 6*4 = 214
        //   视口可用 = 框高 - 8  →  框高 ≥ 214 + 8 = 222
        // 旧值 150 → 视口可用 142，仅 30*4+4=124 ≤ 142 即「4 行全可见」，武魂行 + 6 旋钮中的最后 2~3 个必须滚动，
        // 19#1「≥180」/20#7「200」的签字承诺不成立；200 也不够（视口 192 只容 6 行：30*6+4=184 ≤ 192 < 214）。
        // --------------------------------------------------------------------------------------------
        public const float ParamPanelRowHeight = 26f;
        public const float ParamPanelRowSpacing = 4f;
        public const float ParamPanelVerticalInset = 4f;
        public const float ParamPanelViewportHeight = 222f;

        private static GameObject s_canvasGo;
        private static RectTransform s_overlay;
        private static RectTransform s_panelRoot;

        // 左栏：搜索 + 类别索引 + 模板列表（片 1b 分页：页码/上一页/下一页 + 页码文本）
        private static TMP_InputField s_searchField;
        private static readonly List<Button> s_categoryBtns = new List<Button>();
        private static ScrollRect s_templateScroll;
        private static readonly List<PreviewRow> s_previewRows = new List<PreviewRow>();
        // F11 第 12 条：本地模板自删二次确认（同 SkillLibraryAdminPanel 移除二次确认先例；3 秒窗）
        private static string s_templateDeleteConfirmId;
        private static float s_templateDeleteConfirmAt = -1f;
        private const float TemplateDeleteConfirmWindowSeconds = 3f;
        private static Button s_pagePrevBtn;
        private static Button s_pageNextBtn;
        private static TMP_Text s_pageLabel;
        private static Button s_libraryRejectBtn;   // R-s2 s2e：拒收门红字行（左栏，有拒收才显示）
        private static TMP_Text s_libraryRejectLabel;
        private static float s_listBaseTop;   // fix-s2e-redrow：列表基准顶 y（红行未占位时）
        private static float s_listBaseH;     // fix-s2e-redrow：列表基准高（列表底/页脚固定）
        // 当前页码（0 基）。筛选/搜索变化一律复位到 1 页（见 ResetTemplatePage）；渲染入口还要过 ClampPage。
        private static int s_templatePage;

        // 右栏：标题 + 卡片流
        // 批 C P3a（2026-12-11 单档化）：三档切换器（两个按钮数组字段）与顶部主动/被动分流页签
        // 已整体退役——只剩一档（type 下拉改到基础卡里做，见 forge.split 族退役）。
        private static TMP_Text s_editorName;

        // 批 C P3a：基础卡身份/演出折叠组的展开态（纯 UI 内存态，不写盘、不入序列化）。
        // 身份组默认展开（name/school 是红点必填项，藏起来等于让人找不到红点），演出组默认收起（低频）。
        private static bool s_identityGroupOpen = true;
        private static bool s_presentationGroupOpen;
        private static ScrollRect s_cardScroll;
        private static RectTransform s_cardContent;

        private static SkillForgeWorkbench s_workbench;
        private static bool s_built;

        // 22 单：右下角外挂预览卡（克隆玩家 Visual 预览，试放/试播动画打在克隆体上）
        private static RectTransform s_previewCard;
        private static RawImage s_previewRaw;
        private static PreviewCloneRig s_previewRig;
        private static TMP_Text s_previewTitle;
        private static GameObject s_previewCanvasGo;
        private const float PreviewCardW = 240f;
        private const float PreviewCardH = 340f;
        private const float SpinLongPressSeconds = 0.25f;

        // 05b：可编辑参数面板 + 试放 + lint 三色 + 效果块增删排序
        private static ScrollRect s_paramScroll;
        private static readonly List<ControlRow> s_controlRows = new List<ControlRow>();
        // 2026-12-08 实时治理上限校验行：与 s_controlRows 同批建/同批清（行本身也在 s_controlRows 里，
        // 这里只存「怎么重算」（LimitHintRow），供 AfterEdit 逐行刷新文本而不重建面板。
        private static readonly List<LimitHintRow> s_limitHintRows = new List<LimitHintRow>();
        // UX 批 D-21（2026-12-15）：卡级「缺：X」提示行的登记表——lint 缓存刷新后按 (kind, payloadIndex) 从缓存补刷，
        // 不再只依赖 RebuildParamPanel 构建期那一次写入；与 s_controlRows 同批清空。
        private static readonly List<CardHintEntry> s_requiredCardHints = new List<CardHintEntry>();
        private static TMP_Text s_lintText;
        // forge-audit §4.4（2a 单）：最近一次创造授权 verdict（CanUse/CanCreate/CanSubmit 三态）缓存，
        // 供后续 UI 单按钮分叉读取（CanCreate=直入池 / !CanCreate&&CanSubmit=待审队列）；默认 fail-closed 全 false。
        private static ForgePermissionVerdict s_authorizeVerdict;
        // 批 C P4（必填禁保存片）：lint 结果缓存 —— 保存按钮置灰与卡片/行红点共用**同一次**计算。
        // 为什么缓存而不是每次现算：面板「四条 LintForEdit 调用点」是既有源码锁（BatchBUiSmallTests），
        // 渲染路径里再算一次就变成第五处调用 ⇒ 直接违反锁；所以 RebuildLint 算一次，卡片与行只读它。
        // 引用相等校验 s_lintReportDef：换模板后若还没重算过 lint，一律按「无红点」渲染，绝不把上一条定义的红串过来。
        private static SkillDefLintReport s_lintReport;
        private static SkillDefV3 s_lintReportDef;
        private static TMP_Text s_trialResult;
        // R1d C02：空态引导独立常显 label（不再挂在试放结果区，默认 cfg 下也可见）
        private static TMP_Text s_emptyHint;
        private static Button s_trialBtn;
        private static Button s_saveAsBtn;
        // 2026-12-07 换皮片 2′（§片 2.1）：「复制为自定义」入口（换 dd_custom_ 身份落编辑区，不写盘）
        private static Button s_copyCustomBtn;
        private static int s_selectedPayloadIndex = -1;
        private static float s_lastTrialTime = -1f; // 23 单：试放防抖（0.5s 冷却）

        /// <summary>
        /// 27 隐藏闸（尘拍板 2026-11-29）：试放入口可见性——判定单源在 Core（SkillForgeTrial.IsEntryVisible），
        /// cfg 未绑定/取不到按隐藏（fail-closed）。按钮显隐与 OnTrial 入口闸同读此属性，不出现两套口径。
        /// </summary>
        private static bool TrialCastVisible
        {
            get
            {
                var entry = DouluoPlugin.CfgForgeTrialCastVisible;
                return SkillForgeTrial.IsEntryVisible(entry == null ? (bool?)null : entry.Value);
            }
        }

        // 批 C P3c（2026-12-11 单档化收官）：卡片流选中。**顶层平铺列表已撤**（裁决①a：默认视图 = 基础卡），
        // 所以初值不再是 null 而是 Common；「收起某张卡」= 回到基础卡（见 OnSelectCard），
        // 语义与「关掉卡片回到根视图」完全一致，面板再没有「无卡 → 75 键平铺」这条路径。
        // Payload 卡用 s_selectedPayloadIndex 记块下标，其余卡按 CardKind 记。
        private static SkillForgeCardKind? s_selectedCard = SkillForgeCardKind.Common;

        // 26c C1：模块化阶段存在标记（瞄准/投送卡可删；默认全在，选模板时重置）
        private static SkillForgeStagePresence s_presence = new SkillForgeStagePresence();

        // 05c：撤销/重做 + 保存到库 + 自动描述 + 预算预览
        private static SkillForgeHistory s_history;

        // C 平衡批 紧跟小批③（2026-12-14）：工坊「设了持续扣 ⇒ 一次性缺省 10 自动清 0」的**本次编辑会话**状态。
        // 为什么需要：政策边界要求「仅当本次编辑会话内作者未手改过一次性三值才清」——面板原本没有 dirty 标记，
        // 故这里补一份最小会话账：选中模板/复制（ResetEditorForDefinition）与分享码导入（自带复位段）即清零；
        // 作者在面板手改 cost_spirit / cost_stamina / cost_hp 即置位；同一次编辑的重复通知由
        // s_sessionDrainDefaultsHandled 幂等挡住（D-38 教训）。决定表全部在 Core（SkillCostPressureRules）。
        private static bool s_sessionOneShotAuthorEdited;
        private static bool s_sessionDrainDefaultsHandled;
        // 增删段批（2026-12-18 尘需求）：composition（伤害拆散）分段行的**面板会话记忆**——
        // 玩家点「＋ 加一段」多出来的空白行不在 def 的 raw 里，而每次成功编辑都会 RebuildParamPanel() 从 raw 重画，
        // 故这里记住「该块想显示几行」。key 带定义实例（换定义不命中），切模板/导入/块增删移/换种类/关拆散时清。
        private static readonly ForgeCompositionRowMemory s_compositionRowState = new ForgeCompositionRowMemory();
        private static Button s_saveBtn;
        // forge-audit §4.7：保存按钮标签（「提交服务器」/「提交审核」按 verdict 三态分叉刷新，故需持有 label 引用）
        private static TMP_Text s_saveBtnLabel;
        private static Button s_undoBtn;
        private static Button s_redoBtn;

        // --------------------------------------------------------------------------------------------
        // M8-演出精校（动作循环单）：anim_spec 字段行升级 + 时间轴编辑区状态
        // --------------------------------------------------------------------------------------------
        private static bool s_animLoopExpanded;              // 时间轴区展开/收起（换模板/关面板复位）
        private static AnimLoopArea s_animLoopArea;          // 展开的时间轴区（RebuildParamPanel 时销毁重建）
        private static TMP_Text s_animLoopRowLabel;          // anim_spec 字段行按钮 label（富显示回写用）
        private static Button s_animLoopToggleBtn;
        private static TMP_Text s_animLoopToggleLabel;
        private static string s_animLoopAction;              // 当前动作 token（Trigger1，冻结/完整预览的 state 名）
        private static float s_animLoopA;                    // 会话内拖柄值（0~1，拖拽结束才写回 def）
        private static float s_animLoopB;
        private static float s_animLoopScrubT;               // 进度条当前值（仅预览，不写回）
        private const float AnimLoopAreaPlainH = 92f;        // 无兜底提示行的高度
        private const float AnimLoopAreaHintH = 112f;        // 含兜底提示行的高度
        private static Button s_clearBtn; // 25c D2：清空当前效果块（二次确认）
        private static Button s_descAutoBtn;
        private static TMP_Text s_descPreview;
        private static TMP_Text s_budgetText;

        // 25c D2：清空二次确认遮罩（参考 AwakenPanel 双按钮确认先例）
        private static RectTransform s_confirmOverlay;

        // 15a：分享码弹窗（导出展示框 readOnly 可选中 + 导入粘贴框 + 结果/错误文案区）
        private static RectTransform s_shareOverlay;
        private static TMP_InputField s_shareCodeField;
        private static TMP_InputField s_shareImportField;
        private static TMP_Text s_shareResult;

        private sealed class ControlRow
        {
            public RectTransform Root;
            public TMP_Text Label;
            public InputField Input;
            public Button Button;
            public TMP_Text ButtonLabel;
            public TMP_Text Error;
            public string Field;
            public SkillForgeControl Control;

            /// <summary>
            /// fix 批 4 · D-09 伴修：本行属于第几个效果块（−1 = 非块行）。
            /// 行级「缺：X」的块下标判据靠它（payload issue 的 i 必须等于本值，防跨块误标）。
            /// </summary>
            public int PayloadIndex = -1;
        }

        /// <summary>
        /// 实时治理上限校验行（显示层）：行本体是 <see cref="ControlRow"/>（复用 <see cref="BuildHintRow"/> 的行形），
        /// <see cref="Probe"/> 返回当下该字段的红字整句（空串 = 不显示 ⇒ 行折叠）。
        /// 上限与文案单源在 Core <see cref="SkillForgeLimitRules"/>；本类只负责「取当前值 → 问一下 → 显示」。
        /// </summary>
        private sealed class LimitHintRow
        {
            public ControlRow Row;
            public Func<SkillDefV3, string> Probe;
        }

        /// <summary>UX 批 D-21：卡级「缺：X」提示行登记项（行 + 归属卡 kind + 块下标）。</summary>
        private sealed class CardHintEntry
        {
            public ControlRow Row;
            public SkillForgeCardKind Kind;
            public int PayloadIndex;
        }

        // --------------------------------------------------------------------------------------------
        // M8-演出精校（动作循环单）：anim_spec 时间轴编辑区。
        // 高度核算（与视口锁同口径）：AnimLoopAreaHintH(112) + 字段行 ParamPanelRowHeight(26) = 138 ≤ ParamPanelViewportHeight(222)，
        // 展开时行+编辑区无需滚动即可同屏（xUnit 算术锁）；收起时区域不渲染=零挤压，D17 双栏骨架与视口核算锁零改动。
        // --------------------------------------------------------------------------------------------
        private sealed class AnimLoopArea
        {
            public RectTransform Root;
            public LayoutElement Layout;
            public RectTransform Track;          // 时间轴（scrub 拖拽面）
            public RectTransform HandleA;        // 循环段起点柄 a
            public RectTransform HandleB;        // 循环段终点柄 b
            public Image SegBand;                // [a,b] 高亮带
            public TMP_Text InfoLabel;           // 「循环 a%~b%」
            public TMP_Text ProgressLabel;       // 「进度 t%」
            public TMP_Text HintLabel;           // 兜底提示（含引导无 seg 才显）
            public Button FullPreviewBtn;
            public Button ClearSegBtn;
            public AnimLoopDrag Scrub;
            public AnimLoopDrag DragA;
            public AnimLoopDrag DragB;
        }

        private sealed class PreviewRow
        {
            public RectTransform Root;
            public Button Button;
            public Image Bg;
            public TMP_Text Name;
            public TMP_Text Preview;
            public TMP_Text Budget;
        }

        // ============================================================================================
        // 入口按钮（挂技能子页签右上角，幂等）
        // ============================================================================================

        /// <summary>在技能子页签右上角挂「魂技工坊」入口（可重复调用，旧按钮先销毁再重建）。</summary>
        public static void BuildEntry(RectTransform skillsView)
        {
            if (skillsView == null) return;
            var existing = skillsView.Find("SkillForgeEntry");
            if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

            // 入口 x 由 EntryButtonStrip 从右到左紧挨排布（Relayout 动态写 anchoredPosition.x；原固定锚点 w-88 与 float w 计算已移除）。
            // B35：入口钮走 ForgeTab 的 Legacy 分支（与角色页签同皮肤，不套 SetActionButtonLook；字色由 DdTabButton 按态走）。
            var btn = ForgeTab(skillsView, "SkillForgeEntry", "魂技工坊",
                new Vector2(0f, 6f), new Vector2(76f, 24f), 11, out TMP_Text _);
            if (btn == null) return;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            btn.onClick.AddListener(Open);
            s_entryBtn = btn;
            EntryButtonStrip.Register((RectTransform)btn.transform, 76f, () => true);
        }

        // ============================================================================================
        // 面板与遮罩（独立全屏 Canvas，幂等，只建一次）
        // ============================================================================================

        public static void BuildPanel()
        {
            EnsureHost();
            if (s_built || s_canvasGo == null) return;

            s_overlay = DdUiKit.NewRect(s_canvasGo.transform, "SkillForgeOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_overlay.offsetMin = Vector2.zero;
            s_overlay.offsetMax = Vector2.zero;

            var backdrop = DdUiKit.NewBackdrop(s_overlay, "Backdrop", new Color(0f, 0f, 0f, 0.6f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            s_backdropBtn = backdropBtn;
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(Close);

            s_panelRoot = DdUiKit.NewWoodCenteredPanel(s_overlay, "Panel", new Vector2(PanelW, PanelH), 5f, 4f);   // r28：木纹 + litpanel（独立画布回落 FallbackWood）

            // B32：统一标题条（tokens §2：card 底 + cardBd 2px 金边 + 金标题 20 粗左对齐，中线 27）
            Text titleText;
            DdUiKit.NewTitleBar(s_panelRoot, PanelW, "魂技工坊", out titleText);

            var closeBtn = ForgeTab(s_panelRoot, "CloseBtn", "关闭",
                new Vector2(PanelW - 86f, 13f), new Vector2(64f, 28f), 12, out TMP_Text _);
            s_closeBtn = closeBtn;
            if (closeBtn != null)
            {
                closeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                closeBtn.onClick.AddListener(Close);
            }

            DdUiKit.NativeDivider(s_panelRoot, "DivTitle", new Vector2(LeftX, 50f), PanelW - LeftX * 2f);

            BuildLeftColumn();
            BuildRightColumn();
            BuildPreviewCard();
            BuildClearConfirmOverlay();
            BuildShareOverlay(); // 15a：分享码导出/导入弹窗（挂在清空确认遮罩之后，自然置顶）

            s_built = true;
            UiModalStack.RegisterEscPreHandler(ConsumeDropdownEscape); // 26b：浮层开时 Esc 优先收浮层
            s_canvasGo.SetActive(false);
        }

        private static void BuildLeftColumn()
        {
            // 搜索框（forge-audit §4.7：顶部让位「我的投稿」折叠区，y 56→88；折叠区头占 56~82）
            s_searchField = BuildSearchField(s_panelRoot, "SearchField",
                new Vector2(LeftX, 88f), new Vector2(LeftW, 28f));
            if (s_searchField != null)
            {
                // C 搜索不过滤（M8-20）：改用 TMP_InputField 后 onValueChanged 逐键触发即过滤；onEndEdit 仅回车/失焦兜底。
                s_searchField.onValueChanged.AddListener(delegate { OnSearchChanged(); });
                s_searchField.onEndEdit.AddListener(delegate { OnSearchChanged(); });
            }

            // 八类筛选索引：全部 + 8 类，3 列 × 3 行
            const float catW = (LeftW - 8f * 2f) / 3f;
            const float catH = 24f;
            const float catGapY = 6f;
            float catTop = 126f;   // forge-audit §4.7：顶部让位「我的投稿」折叠区，94→126
            for (int i = 0; i < 9; i++)
            {
                int col = i % 3;
                int row = i / 3;
                var btn = DdUiKit.NativeTab(s_panelRoot, "CatBtn" + i, "",
                    new Vector2(LeftX + col * (catW + 8f), catTop + row * (catH + catGapY)),
                    new Vector2(catW, catH), 11, out TMP_Text label);
                if (btn == null) { s_categoryBtns.Add(null); continue; }
                btn.navigation = new Navigation { mode = Navigation.Mode.None };
                int idx = i;
                btn.onClick.AddListener(delegate { OnCategoryClicked(idx); });
                s_categoryBtns.Add(btn);
            }

            // 模板列表（预览卡流）——片 1b 分页：底部留一行页脚（上一页 / 页码 / 下一页）
            float listTop = catTop + 3 * (catH + catGapY) + 6f;
            const float footerH = 22f;
            const float footerGap = 4f;
            float listH = Mathf.Max(120f, PanelH - listTop - 16f - footerH - footerGap);
            s_listBaseTop = listTop;   // fix-s2e-redrow：存基准布局，红行占位时列表顶下移/高缩由此推算
            s_listBaseH = listH;
            RectTransform content;
            s_templateScroll = DdUiKit.NativeScrollBox(s_panelRoot, "TemplateScroll",
                new Vector2(LeftX, listTop), new Vector2(LeftW, listH), 4f, 4f, 4f, out content, DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);   // r38：独立面板列表底
            s_templateScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_templateScroll.scrollSensitivity = 40f; // B 滚轮失效：调高滚轮灵敏度自然滚动（左目录）
            // Fix 8：列表末行渐隐——底部 4 条 ScrollWoodFill 渐隐带（r38：随独立面板列表底，木纹透出）（上透明下实底），末行不再硬裁。
            AddBottomFade(s_templateScroll.transform, 4f, LeftW - 17f, 4f, 16f, DdUiKit.NativePalette.ScrollWoodFill);   // r38：渐隐带随列表底（木纹透出）

            // 页脚：上一页 / 页码 / 下一页。
            // 两枚按钮**恒可点**（边界处夹持为无操作）——刻意不置灰：置灰要进 enabled_conditional 白名单，
            // 白白多改一套探针锁；而页码文本已把「第 N/M 页」说清楚，边界点击不会让人误判。
            float footerY = listTop + listH + footerGap;
            const float pageBtnW = 60f;
            s_pagePrevBtn = ForgeTab(s_panelRoot, "PagePrevBtn", "上一页",
                new Vector2(LeftX, footerY), new Vector2(pageBtnW, footerH), 11, out TMP_Text _);
            if (s_pagePrevBtn != null)
            {
                s_pagePrevBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_pagePrevBtn.onClick.AddListener(OnPagePrev);
            }
            s_pageNextBtn = ForgeTab(s_panelRoot, "PageNextBtn", "下一页",
                new Vector2(LeftX + LeftW - pageBtnW, footerY), new Vector2(pageBtnW, footerH), 11, out TMP_Text _);
            if (s_pageNextBtn != null)
            {
                s_pageNextBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_pageNextBtn.onClick.AddListener(OnPageNext);
            }
            s_pageLabel = DdUiKit.NativeText(s_panelRoot, "PageLabel",
                new Vector2(LeftX + pageBtnW + 6f, footerY), new Vector2(LeftW - 2f * pageBtnW - 12f, footerH),
                10, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleCenter, false);
            if (s_pageLabel != null)
            {
                s_pageLabel.enableAutoSizing = false;
                s_pageLabel.textWrappingMode = TextWrappingModes.NoWrap;
                s_pageLabel.overflowMode = TextOverflowModes.Ellipsis;
                s_pageLabel.text = SkillForgeListPaging.PageLabel(0, 0);
            }

            // R-s2 s2e：拒收门汇总警告行（左栏类目按钮行下方、模板列表上方）。有拒收 ⇒ 显示一行红字，
            // 无拒收 ⇒ 隐藏（SetActive(false) 不占视觉空间）。有拒收时覆盖列表顶部是刻意的：拒收是罕见且
            // 需优先可见的事实（预览卡让位给警告）。锚 = forge.library.reject（RealButton，探针可读 label 文本）。
            s_libraryRejectBtn = ForgeTab(s_panelRoot, "LibraryRejectBtn", "",
                new Vector2(LeftX, listTop), new Vector2(LeftW, 20f), 11, out s_libraryRejectLabel);
            if (s_libraryRejectBtn != null)
            {
                s_libraryRejectBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_libraryRejectBtn.onClick.AddListener(OnLibraryRejectClick);
                s_libraryRejectBtn.gameObject.SetActive(false); // 无拒收默认隐藏
            }
            RefreshLibraryRejectRow();

            // forge-audit §4.7：玩家侧「我的投稿」折叠区（默认收起），挂载在工坊库列表页顶部（左栏最上方）。
            // 折叠内容浮层覆盖下方搜索/类目/列表（不挤压既有布局），故本块在左栏最后建（层级最后 ⇒ 盖在上层）。
            SkillForgeMySubmissionsView.Build(s_panelRoot, LeftX, LeftW);
        }

        /// <summary>
        /// R-s2 s2e：拒收门红字行刷新（左栏）。无拒收 ⇒ 隐藏；有拒收 ⇒ 显示一行「⚠ 摘要」。
        /// 颜色在 SetActive(true) 之后设（覆盖 DdTabButton 的态切换字色，保证真的是红字）。
        /// </summary>
        private static void RefreshLibraryRejectRow()
        {
            string summary = SkillForgeLibraryStore.LastRejectSummary;
            bool has = !string.IsNullOrEmpty(summary);
            if (s_libraryRejectBtn != null) s_libraryRejectBtn.gameObject.SetActive(has);
            // fix-s2e-redrow：红行多行文本按实际行高预留高度（不再固定 20f 溢出叠字），列表顶 y 随红行下移。
            float redH = 0f;
            if (has && s_libraryRejectLabel != null)
            {
                // fix 批 1 · D-13（根因 ①）：测量必须走**显式宽度重载**且**先设宽再测** ——
                // 无宽重载 = 不换行（按单行测高），5 行摘要会被算成 1 行高 ⇒ 红行高度少算、列表顶下移不足 ⇒ 叠字。
                // 溢出方向（根因 ②）：对齐改 UpperCenter，文本只向下溢出，不再从垂直居中处上下分裂（首行压 chips）。
                var labelRt = s_libraryRejectLabel.rectTransform;
                s_libraryRejectLabel.text = "⚠ " + summary;
                s_libraryRejectLabel.alignment = TextAlignmentOptions.Top;   // 顶部中（TMP 枚举；溢出只向下，不再上下分裂）
                labelRt.sizeDelta = new Vector2(LeftW, labelRt.sizeDelta.y);
                s_libraryRejectLabel.ForceMeshUpdate();
                float pref = s_libraryRejectLabel.GetPreferredValues(s_libraryRejectLabel.text, LeftW, 0f).y;
                redH = SkillForgeRejectRowLayout.RedRowHeight(pref);
                var btnRt = s_libraryRejectBtn.transform as RectTransform;
                if (btnRt != null) btnRt.sizeDelta = new Vector2(LeftW, redH);
                // UX 批 D-42（2026-12-15 尘拍 P4=A）：NativeTab 三子 Image（Bg/FrameOuter/FrameInner）随红行新高等比撑开，
                // 否则背景缩在中间、琥珀顶边穿字（助手落 DdUiKit，与 NativeTab 创建式同式单源）。
                DdUiKit.SyncNativeTabVisuals(s_libraryRejectBtn, LeftW, redH);
                // label rect 随红行高同步（NativeTab label 固定 sizeDelta 非拉伸，须显式改高方不溢出）。
                labelRt.sizeDelta = new Vector2(LeftW, redH);
                // 颜色（根因 ③）：DdTabButton 每次态切换会把 LabelText 重置成 TabGlass 态色 ⇒ WarnRed 被米白覆盖。
                // 走 PinTabLabelColor 把字色钉住（对所有态切换路径生效），不再用裸 color 赋值。
                DdUiKit.PinTabLabelColor(s_libraryRejectBtn, DdUiKit.NativePalette.WarnRed);
            }
            // 列表顶随红行下移（无拒收 shift=0 回基准）；列表底/页脚固定 ⇒ 高缩 shift；Viewport 拉伸/fade 底锚自动跟随。
            if (s_templateScroll != null)
            {
                var scrollRt = s_templateScroll.transform as RectTransform;
                if (scrollRt != null)
                {
                    float shift = SkillForgeRejectRowLayout.ListShift(has, redH);
                    scrollRt.anchoredPosition = new Vector2(LeftX, -SkillForgeRejectRowLayout.ListTop(s_listBaseTop, shift));
                    scrollRt.sizeDelta = new Vector2(LeftW, SkillForgeRejectRowLayout.ListHeight(s_listBaseH, shift));
                }
            }
        }

        /// <summary>R-s2 s2e：红字行点击（左栏单行 Ellipsis 可能截断；点击把完整摘要写进右栏状态文本）。</summary>
        private static void OnLibraryRejectClick()
        {
            string summary = SkillForgeLibraryStore.LastRejectSummary;
            if (s_lintText != null && !string.IsNullOrEmpty(summary)) SetLintText(summary);
        }

        private static void BuildRightColumn()
        {
            // B32：「正在编辑：<技能>」做成标题条里的 chip（原 y=12 木面金标题，与标题条同位；tokens §2 chip 口径）
            s_editorName = DdUiKit.NewTitleChip(s_panelRoot, 134f, 320f, "未选择模板");
            if (s_editorName != null)
            {
                s_editorName.enableAutoSizing = false;
                s_editorName.textWrappingMode = TextWrappingModes.NoWrap;
                s_editorName.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 批 C P3a（单档化）：三档切换壳已撤（原三枚档位页签占 RightX+360~588，现留给卡片流与状态栏）

            // D2：按钮行分组排布（操作 | 保存 | 历史 | 三档切换）；片 5c 按 design §30.2 改为间距 4 + 短标签，
            // 行内七枚按钮与三档零重叠（坐标表见下方注释，锁面 tests/ForgeW5cConvergeTests）。
            s_trialBtn = ForgeTab(s_panelRoot, "TrialBtn", "试放",
                new Vector2(RightX, 56f), new Vector2(64f, 26f), 12, out TMP_Text _);
            if (s_trialBtn != null)
            {
                s_trialBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_trialBtn.onClick.AddListener(OnTrial);
                // 27 隐藏闸（尘拍板 2026-11-29）：玩家只允许做完技能获取后释放，工坊「试放」默认隐藏。
                // 隐藏用 active 族（不渲染即不挡点击=自然让位）；按钮位置常量不动，dev 开 cfg 时布局与已验收布局一致。
                if (!TrialCastVisible) s_trialBtn.gameObject.SetActive(false);
            }

            // F11 第 12 条（尘拍板）：按钮改名——「另存」→「保存到本地」（存本地模板文件，只本机）；
            // 「保存到库」→「提交服务器」（写本地定义库 + 投稿世界注册表）——玩家一眼分清落在哪。
            // 新布局（相对 RightX=316，间距 4，零重叠）：试放 0~64 / 保存到本地 68~140 (72) /
            // 提交服务器 144~216 (72) / 撤销 220~256 / 重做 260~296 / 清空 300~336 / 复制 340~388；
            // 批 C P3a 三档壳已撤 ⇒ 388 之后为空（不再占位）。锁面 tests/ForgeW5cConvergeTests。
            s_saveAsBtn = ForgeTab(s_panelRoot, "SaveAsBtn", "保存到本地",
                new Vector2(RightX + 68f, 56f), new Vector2(72f, 26f), 12, out TMP_Text _);
            if (s_saveAsBtn != null)
            {
                s_saveAsBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_saveAsBtn.onClick.AddListener(OnSaveAs);
            }

            // 2026-12-07 换皮片 2′（§片 2.1 + §8 P0-6）：换皮入口——当前模板 → dd_custom_ 身份 → 落编辑区。
            // 片 5c（§30.2）：「复制为自定义」改标签「复制」+ 48 宽；F11 改名后顺延到 340~388（间距 4）；
            // 恒可点（未选模板时只在状态栏回一句人话，与「保存到本地」同款，故探针 expect 记 ExpectEnabled 而非 conditional）。
            s_copyCustomBtn = ForgeTab(s_panelRoot, "CopyCustomBtn", "复制",
                new Vector2(RightX + 340f, 56f), new Vector2(48f, 26f), 12, out TMP_Text _);
            if (s_copyCustomBtn != null)
            {
                s_copyCustomBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_copyCustomBtn.onClick.AddListener(OnCopyAsCustom);
            }

            s_saveBtn = ForgeTab(s_panelRoot, "SaveBtn", "提交服务器",
                new Vector2(RightX + 144f, 56f), new Vector2(72f, 26f), 12, out s_saveBtnLabel);
            if (s_saveBtn != null)
            {
                s_saveBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_saveBtn.onClick.AddListener(OnSaveToLibrary);
                // 批 C P4 + 2026-12-19 配色语义统一（尘拍方案 A）：本钮经 ForgeTab 创建 ⇒ 已自带动作按钮外观
                // （可点 = 深炭底 + 金框 + 暖白字；不可点 = 浅灰玻璃底 + 无金框 + 淡灰字）——
                // 置灰不再落进全仓「Disabled = 当前页签激活档（亮金）」而被读成「已选中」，所以此处不再额外调
                // SetDisabledLookDim。可点性仍只由 RebuildLint 的 interactable 赋。
            }

            // D2：按钮行与卡片流区之间分隔线（真分隔线宽度，非 1px 点）
            DdUiKit.NativeDivider(s_panelRoot, "DivActionRow", new Vector2(RightX, 84f), RightW);

            s_undoBtn = ForgeTab(s_panelRoot, "UndoBtn", "撤销",
                new Vector2(RightX + 220f, 56f), new Vector2(36f, 26f), 12, out TMP_Text _);
            if (s_undoBtn != null)
            {
                s_undoBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_undoBtn.onClick.AddListener(OnUndo);
            }

            s_redoBtn = ForgeTab(s_panelRoot, "RedoBtn", "重做",
                new Vector2(RightX + 260f, 56f), new Vector2(36f, 26f), 12, out TMP_Text _);
            if (s_redoBtn != null)
            {
                s_redoBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_redoBtn.onClick.AddListener(OnRedo);
            }

            // D2：清空当前全部卡片（撤销/重做旁，二次确认防误清；范围含固定阶段卡）
            s_clearBtn = ForgeTab(s_panelRoot, "ClearBtn", "清空",
                new Vector2(RightX + 300f, 56f), new Vector2(36f, 26f), 12, out TMP_Text _);
            if (s_clearBtn != null)
            {
                s_clearBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_clearBtn.onClick.AddListener(OnClearCards);
            }

            var addPayloadBtn = ForgeTab(s_panelRoot, "AddPayloadBtn", "＋效果块",
                new Vector2(RightX + RightW - 76f, 92f), new Vector2(76f, 20f), 11, out TMP_Text _);
            s_addPayloadBtn = addPayloadBtn;
            if (addPayloadBtn != null)
            {
                addPayloadBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                addPayloadBtn.onClick.AddListener(OnAddPayload);
            }

            // 卡片流标题 + 横向滚动容器
            var flowLabel = DdUiKit.NativeText(s_panelRoot, "FlowLabel", new Vector2(RightX, 92f), new Vector2(RightW, 20f),
                // r34 解冲突：main 在这里新增了 s_flowLabel = flowLabel;（功能行必须保留），
                // 字色取我们的皮肤口径 BodyText（原版木纹底上的白字）。
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            s_flowLabel = flowLabel;
            if (flowLabel != null) flowLabel.text = "效果块卡片流";

            // 批 C P3a（单档化）：顶部主动/被动分流页签已退役——
            // type 现在只从**基础卡的「技能类型」下拉**改（单入口，spec §4/§7）。

            s_cardScroll = BuildHorizontalScroll(s_panelRoot, "CardFlowScroll",
                new Vector2(RightX, 116f), new Vector2(RightW, 138f), out s_cardContent);

            // R1d C02：空态引导独立常显（与试放隐藏闸无关）。位置=卡片流区（未选中模板时该区必空），
            // 只盖一层 raycastTarget=false 文本，选了模板立即 SetActive(false) → 不占位、不挤压、不改封板布局。
            // 文案单源 = SkillForgeEmptyStateRules.HintText（R1d-r3 迁至 src/Core，纯核心层唯一定义处）。
            s_emptyHint = DdUiKit.NativeText(s_panelRoot, "EmptyHint", new Vector2(RightX, 116f), new Vector2(RightW, 138f),
                13, DdUiKit.UiReskin.InkDim, TextAnchor.MiddleCenter, false);
            if (s_emptyHint != null)
            {
                s_emptyHint.text = SkillForgeEmptyStateRules.HintText;
                s_emptyHint.enableAutoSizing = false;
                s_emptyHint.textWrappingMode = TextWrappingModes.Normal;
                s_emptyHint.gameObject.SetActive(false);
            }

            // 参数面板（b 片：档位驱动的可编辑控件流，替换 05a 只读基础档预览）
            var paramLabel = DdUiKit.NativeText(s_panelRoot, "ParamLabel", new Vector2(RightX, 258f), new Vector2(RightW, 20f),
                12, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (paramLabel != null) paramLabel.text = "参数面板";

            // R1d C01：视口 150 → ParamPanelViewportHeight(222)，容下武魂常驻行 + 基础档 6 旋钮全可见（核算见常量区注释）。
            RectTransform paramContent;
            s_paramScroll = DdUiKit.NativeScrollBox(s_panelRoot, "ParamScroll",
                new Vector2(RightX, 280f), new Vector2(RightW, ParamPanelViewportHeight),
                ParamPanelRowSpacing, ParamPanelVerticalInset, ParamPanelVerticalInset, out paramContent, DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);   // r38：独立面板列表底
            s_paramScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_paramScroll.scrollSensitivity = 40f; // B 滚轮失效：调高滚轮灵敏度自然滚动（参数面板）

            // lint 三色状态（红拦截试跑/保存，黄可存+标注，绿可存）
            // refine#10 ①：高度 36→48（≈3 行 @11pt）；fix 批 1b · D-17 起不再限行数（滚动容器全量显示）。
            // R1d C01：整栈顺延 +72（与参数面板视口 150→222 同增），相对间距（+4/相邻/+4/+4/+2）与底部 4px 全保持原样。
            // UX 批 D-24（2026-12-15 尘拍 P1=A）：外框 48→72（视口 40→64，≈4 行 @11pt），右栏下栈整体下移（见下各坐标）。
            // fix 批 1b · D-17（甲案：框内滚动）：lint 区改**滚动容器 + 全量显示**（删「另有 N 条未显示」折叠）。
            // 位置/高度契约（RightX/506 起、高 72、下接试放结果区 578）；内容 TMP 进 scroll content，
            // 高度由 SetLintText 用**显式宽测高**写 LayoutElement ⇒ 内容随文本增长、超 4 行滚轮可达（不再 Ellipsis 截断）。
            RectTransform lintContent;
            var lintScroll = DdUiKit.NativeScrollBox(s_panelRoot, "LintScroll", new Vector2(RightX, 506f), new Vector2(RightW, 72f),
                0f, 0f, 0f, out lintContent, DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            lintScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            lintScroll.scrollSensitivity = 40f;
            s_lintText = DdUiKit.NativeText(lintContent, "LintText", new Vector2(0f, 0f),
                new Vector2(SkillForgeHintRowLayout.ContentWidthFor(RightW), LintScrollViewportHeight),
                11, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
            if (s_lintText != null)
            {
                s_lintText.enableAutoSizing = false;
                s_lintText.textWrappingMode = TextWrappingModes.Normal;
                s_lintText.overflowMode = TextOverflowModes.Overflow;   // 全量铺开，溢出交给滚动容器
                var lintLe = s_lintText.gameObject.AddComponent<LayoutElement>();
                lintLe.minHeight = LintScrollViewportHeight;
                lintLe.preferredHeight = LintScrollViewportHeight;
            }

            // 23 单：试放真机结果区放大为 80px 独立可见（原 30px 多行回显溢出）
            // refine#10 ①：让出 8px 给上面的 lint 多一行（当时 474→482、高 80→72、底 554）。
            // R1d C01 整栈 +72；UX 批 D-24/P5（2026-12-15）：参数面板底 502 → lint 506~578（高 72）→ 本区 578~650 → 预算行 654（高 54），相邻 4px 间距不变。
            s_trialResult = DdUiKit.NativeText(s_panelRoot, "TrialResult", new Vector2(RightX, 578f), new Vector2(RightW, 72f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.UpperLeft, false);
            if (s_trialResult != null)
            {
                s_trialResult.enableAutoSizing = false;
                s_trialResult.textWrappingMode = TextWrappingModes.Normal;
                s_trialResult.overflowMode = TextOverflowModes.Ellipsis;
                s_trialResult.text = "";
                // 27 隐藏闸：试放结果区（578~650）随入口一并隐藏，玩家看不到「试放」字样也不误导；dev 开 cfg 后原样恢复。
                if (!TrialCastVisible) s_trialResult.gameObject.SetActive(false);
            }

            // 预算预览（G28：期望伤害/覆盖面积/等效成本/总分，超阈值红字警告可保存）
            // UX 批 D-32（2026-12-15 尘拍 P5=A）：单行 NoWrap+Ellipsis 会把尾部负余额/演出超预算红字吃掉 ⇒
            // 改 Normal 换行 + Overflow，并预留最坏 3 行文本高度 54f（R-3 必做：不可只保 2 行 36f）。
            // 下栈按 54 定死：DescAuto/分享按钮 712、DescPreview 734（+34=768）、PanelH 772（底 4px）。
            s_budgetText = DdUiKit.NativeText(s_panelRoot, "BudgetText", new Vector2(RightX, 654f), new Vector2(RightW, 54f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.MiddleLeft, false);
            if (s_budgetText != null)
            {
                s_budgetText.enableAutoSizing = false;
                s_budgetText.textWrappingMode = TextWrappingModes.Normal;
                s_budgetText.overflowMode = TextOverflowModes.Overflow;
            }

            // 自动描述切换（UX 铁律⑦⑤：自动讲结果，手改覆盖 desc_auto=false）
            s_descAutoBtn = ForgeTab(s_panelRoot, "DescAutoBtn", "描述：自动",
                new Vector2(RightX, 712f), new Vector2(96f, 20f), 11, out TMP_Text _);
            if (s_descAutoBtn != null)
            {
                s_descAutoBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                s_descAutoBtn.onClick.AddListener(OnToggleDescAuto);
            }

            // 15a：分享码导出/导入入口（描述行最右，不挤既有按钮；弹窗挂独立遮罩不碰面板布局）
            var exportShareBtn = ForgeTab(s_panelRoot, "ShareExportBtn", "导出码",
                new Vector2(RightX + RightW - 124f, 712f), new Vector2(60f, 20f), 11, out TMP_Text _);
            s_shareExportBtn = exportShareBtn;
            if (exportShareBtn != null)
            {
                exportShareBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                exportShareBtn.onClick.AddListener(OnExportShare);
            }

            var importShareBtn = ForgeTab(s_panelRoot, "ShareImportBtn", "导入码",
                new Vector2(RightX + RightW - 60f, 712f), new Vector2(60f, 20f), 11, out TMP_Text _);
            s_shareImportBtn = importShareBtn;
            if (importShareBtn != null)
            {
                importShareBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                importShareBtn.onClick.AddListener(OnImportShare);
            }

            s_descPreview = DdUiKit.NativeText(s_panelRoot, "DescPreview", new Vector2(RightX, 734f), new Vector2(RightW, 34f),
                11, DdUiKit.UiReskin.Ink, TextAnchor.UpperLeft, false);
            if (s_descPreview != null)
            {
                s_descPreview.enableAutoSizing = false;
                s_descPreview.textWrappingMode = TextWrappingModes.Normal;
                s_descPreview.overflowMode = TextOverflowModes.Ellipsis;
            }
        }

        // ============================================================================================
        // 22 单：右下角外挂预览卡（右栏满，不动面板既有布局，外挂到面板右侧；面板现 920×772（R1d C01 时 712，UX 批 D-24/P5 后 772），22 单当时 920×640）
        // ============================================================================================
        private static void BuildPreviewCard()
        {
            // 26a A3：预览卡挂独立 preview Canvas（全屏 0.5 中心锚，EnsureHost 已保证 s_previewCanvasGo 非空），位置= forge 面板右下角外侧
            s_previewCard = DdUiKit.NewWoodPanel(s_previewCanvasGo.transform,
                "PreviewCard", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(PanelW * 0.5f + 8f + PreviewCardW * 0.5f, -(PanelH * 0.5f - PreviewCardH * 0.5f)),
                new Vector2(PreviewCardW, PreviewCardH), 5f, 4f);

            s_previewTitle = DdUiKit.NativeText(s_previewCard, "Title", new Vector2(8f, 8f), new Vector2(PreviewCardW - 16f - 76f, 20f),
                12, DdUiKit.NativePalette.Accent, TextAnchor.MiddleLeft, false);
            if (s_previewTitle != null) s_previewTitle.text = "预览角色";

            s_previewRaw = DdUiKit.NewRawImage(s_previewCard, "Raw",
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(6f, -34f), new Vector2(PreviewCardW - 12f, PreviewCardH - 40f), Color.white, true); // 25a A4：拖拽旋转需接收射线（交互件豁免）

            // 26a A4：标题右侧 < > 旋转按钮（单击步进 30°，长按持续旋转）
            AddPreviewSpinButton("SpinL", new Vector2(PreviewCardW - 8f - 70f, 6f), "<", -1);
            AddPreviewSpinButton("SpinR", new Vector2(PreviewCardW - 8f - 34f, 6f), ">", 1);
        }

        /// <summary>预览卡旋转按钮：单击（&lt;0.25s）RotateStep(±30°)，长按 StartSpin 持续旋转，松手不再步进（防跳变）。</summary>
        private static void AddPreviewSpinButton(string name, Vector2 pos, string label, int dir)
        {
            var btn = ForgeTab(s_previewCard, name, label, pos, new Vector2(30f, 20f), 12, out TMP_Text _);
            if (btn == null) return;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };

            float pressTime = 0f;
            var trigger = btn.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>();

            var down = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = UnityEngine.EventSystems.EventTriggerType.PointerDown };
            down.callback.AddListener(delegate
            {
                pressTime = Time.unscaledTime;
                if (s_previewRig != null) s_previewRig.StartSpin(dir);
            });
            trigger.triggers.Add(down);

            var up = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = UnityEngine.EventSystems.EventTriggerType.PointerUp };
            up.callback.AddListener(delegate
            {
                bool wasLong = Time.unscaledTime - pressTime >= SpinLongPressSeconds;
                if (s_previewRig != null) s_previewRig.StopSpin(dir);
                if (!wasLong && s_previewRig != null) s_previewRig.RotateStep(dir); // 单击步进；长按已持续转，不再步进
            });
            trigger.triggers.Add(up);

            var exit = new UnityEngine.EventSystems.EventTrigger.Entry { eventID = UnityEngine.EventSystems.EventTriggerType.PointerExit };
            exit.callback.AddListener(delegate { if (s_previewRig != null) s_previewRig.StopSpin(dir); });
            trigger.triggers.Add(exit);
        }

        // ============================================================================================
        // 25c D2：清空二次确认遮罩（参考 AwakenPanel 双按钮确认先例；AlertModal 为单按钮警示框不适用）
        // ============================================================================================
        private static void BuildClearConfirmOverlay()
        {
            s_confirmOverlay = DdUiKit.NewRect(s_overlay, "ClearConfirmOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_confirmOverlay.offsetMin = Vector2.zero;
            s_confirmOverlay.offsetMax = Vector2.zero;
            s_confirmOverlay.SetAsLastSibling();

            DdUiKit.NewBackdrop(s_confirmOverlay, "Backdrop", new Color(0f, 0f, 0f, 0.82f), true);

            var box = DdUiKit.NewWoodCenteredPanel(s_confirmOverlay, "Box", new Vector2(520f, 270f), 5f, 4f);   // r28：木纹 + litpanel
            DdUiKit.PaintDialogBox(box);   // B32：弹窗盒 card + cardBd 2px（tokens §3）

            Text clearTitle = DdUiKit.NewText(box, "Title", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -14f), new Vector2(460f, 32f), 20, DdUiKit.UiReskin.Gold,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow, VerticalWrapMode.Overflow, false);
            clearTitle.fontStyle = FontStyle.Bold;
            clearTitle.text = "清空全部卡片";

            DdUiKit.NewText(box, "Body", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -52f), new Vector2(460f, 70f), 15, DdUiKit.UiReskin.SubWarm,
                TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false)
                .text = "将清空当前技能的全部卡片（含目标/投送/钩子固定阶段），清空后可用「撤销」恢复。确认清空？";

            var btnYes = DdUiKit.NewGlassButton(box, "BtnConfirmClear", new Vector2(-110f, -66f), new Vector2(200f, 44f),
                "确认清空", 16, true);
            s_clearYesBtn = btnYes;
            btnYes.onClick.AddListener(OnConfirmClear);
            DdUiKit.PaintPrimaryButton(btnYes);

            var btnNo = DdUiKit.NewGlassButton(box, "BtnCancelClear", new Vector2(110f, -66f), new Vector2(200f, 44f),
                "取消", 16, false);
            s_clearNoBtn = btnNo;
            btnNo.onClick.AddListener(OnCancelClear);
            DdUiKit.PaintSecondaryButton(btnNo);

            s_confirmOverlay.gameObject.SetActive(false);
        }

        private static void OnClearCards()
        {
            if (s_workbench == null || s_confirmOverlay == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null || !SkillForgeModular.CanClear(def, s_presence)) return;
            s_confirmOverlay.gameObject.SetActive(true);
        }

        private static void OnConfirmClear()
        {
            if (s_confirmOverlay != null) s_confirmOverlay.gameObject.SetActive(false);
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            if (!SkillForgeModular.ClearAll(def, s_presence)) return;
            s_selectedCard = SkillForgeCardKind.Common;
            s_selectedPayloadIndex = -1;
            AfterEdit(def, null); // 入撤销栈可恢复（内部已刷新描述/预算与按钮态）
            RebuildCardFlow();
            RebuildLint();
            RebuildParamPanel(); // 刷新残留效果块参数控件（对齐删除/移动路径）
        }

        private static void OnCancelClear()
        {
            if (s_confirmOverlay != null) s_confirmOverlay.gameObject.SetActive(false);
        }

        // ============================================================================================
        // 独立全屏 Canvas 宿主
        // ============================================================================================

        // ---------- dd_uiprobe 面板级只读探针（B2；纯读取，绝不触发回调、绝不改状态） ----------

        /// <summary>dd_uiprobe panel=skillforge：宿主根节点（主画布 GO；未建返回 null）。</summary>
        public static GameObject ProbeRoot { get { return s_canvasGo; } }

        /// <summary>dd_uiprobe panel=skillforge：主自建 Canvas（未建返回 null）。</summary>
        public static Canvas ProbeCanvas { get { return s_canvasGo != null ? s_canvasGo.GetComponent<Canvas>() : null; } }

        /// <summary>dd_uiprobe panel=skillforge：主面板构建闩（s_built，纯读取）。</summary>
        public static bool ProbeBuilt { get { return s_built; } }

        /// <summary>dd_uiprobe panel=skillforge：主面板可见态 = s_built &amp;&amp; 主画布激活（规格 §1.3）。</summary>
        public static bool ProbeShown { get { return s_built && s_canvasGo != null && s_canvasGo.activeSelf; } }

        /// <summary>dd_uiprobe panel=skillforge.preview：预览子画布根节点（惰性建；未建返回 null）。</summary>
        public static GameObject ProbePreviewRoot { get { return s_previewCanvasGo; } }

        /// <summary>dd_uiprobe panel=skillforge.preview：预览子画布 Canvas（未建返回 null）。</summary>
        public static Canvas ProbePreviewCanvas
        {
            get { return s_previewCanvasGo != null ? s_previewCanvasGo.GetComponent<Canvas>() : null; }
        }

        /// <summary>dd_uiprobe panel=skillforge.preview：预览子画布可见态（建后 SetActive(false)，展开才亮）。</summary>
        public static bool ProbePreviewShown
        {
            get { return s_previewCanvasGo != null && s_previewCanvasGo.activeSelf; }
        }

        /// <summary>dd_uiprobe panel=skillforge.dropdown：下拉浮层根节点（首次展开下拉才建；未建返回 null）。</summary>
        public static GameObject ProbeDropdownRoot { get { return s_dropdownCanvasGo; } }

        /// <summary>dd_uiprobe panel=skillforge.dropdown：下拉浮层 Canvas（未建返回 null）。</summary>
        public static Canvas ProbeDropdownCanvas
        {
            get { return s_dropdownCanvasGo != null ? s_dropdownCanvasGo.GetComponent<Canvas>() : null; }
        }

        /// <summary>dd_uiprobe panel=skillforge.dropdown：下拉浮层可见态（真源=浮层 GO s_dropdownOverlay 的 activeSelf；根 Canvas GO 懒建后恒 active 不可作判据——2026-12-15 ⑧′ A-0 实测教训）。</summary>
        public static bool ProbeDropdownShown
        {
            get { return s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf; }
        }

        private static void EnsureHost()
        {
            if (s_canvasGo != null) return;
            s_canvasGo = new GameObject("DouluoDalu_SkillForge");
            UnityEngine.Object.DontDestroyOnLoad(s_canvasGo);

            var canvas = s_canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = PhantomChoiceSorting.Fallback;

            var scaler = s_canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            s_canvasGo.AddComponent<GraphicRaycaster>();
            if (UnityEngine.EventSystems.EventSystem.current == null)
            {
                var es = new GameObject("DouluoDalu_SkillForgeEventSystem");
                es.AddComponent<UnityEngine.EventSystems.EventSystem>();
                es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
                UnityEngine.Object.DontDestroyOnLoad(es);
            }
            EnsurePreviewCanvas();
        }

        /// <summary>
        /// 26a A3：预览卡独立 Canvas（sortingOrder 恒高于 forge/资源选择器/精调面板同序模态），
        /// 使资源选择器打开时预览卡仍可见（跟随当前模态在顶层）。面板主体仍挂 forge Canvas（被资源选择器正常遮挡）。
        /// </summary>
        private static void EnsurePreviewCanvas()
        {
            if (s_previewCanvasGo != null) return;
            s_previewCanvasGo = new GameObject("DouluoDalu_ForgePreview");
            UnityEngine.Object.DontDestroyOnLoad(s_previewCanvasGo);

            var canvas = s_previewCanvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = PhantomChoiceSorting.Fallback + PhantomChoiceSorting.PreviewBandDelta;

            var scaler = s_previewCanvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            s_previewCanvasGo.AddComponent<GraphicRaycaster>();
            s_previewCanvasGo.SetActive(false);
        }

        // ============================================================================================
        // 开 / 关 / 背包隐藏
        // ============================================================================================

        private static void Open()
        {
            if (s_overlay == null) BuildPanel();
            if (s_overlay == null) return;
            if (s_workbench == null) s_workbench = SkillForgeWorkbench.FromAllTemplates(SkillForgeBaselineLoader.LoadDefs());
            LoadSavedCustoms();
            RefreshLibraryRejectRow(); // R-s2 s2e：库加载后刷新拒收门红字行（EnsureLoaded 已更新 LastRejectSummary）
            LoadSavedTemplates();
            LoadClientCacheCustoms(); // B7（D10）：客机只读缓存里的服务器定义也进目录（来源=服务器，可显式保存到本地）
            RaiseSortingAboveInventory();
            Refresh();
            RebuildPreviewRig();
            s_canvasGo.SetActive(true);
            if (s_previewCanvasGo != null) s_previewCanvasGo.SetActive(true);
            UiModalStack.Open(ModalId, Close);
            TryRefreshAimPreview(); // 21 单（05d 片）：编辑器瞄准反馈预览（与运行时共用同一渲染通路）
        }

        private static void RaiseSortingAboveInventory()
        {
            if (s_canvasGo == null) return;
            int? baseOrder = ResolveInvGuiSortingOrder();
            if (!baseOrder.HasValue) return;
            var canvas = s_canvasGo.GetComponent<Canvas>();
            if (canvas == null) return;
            int target = PhantomChoiceSorting.Raise(baseOrder.Value, PhantomChoiceSorting.Margin, PhantomChoiceSorting.Fallback);
            if (canvas.sortingOrder != target) canvas.sortingOrder = target;
            // 26a A3：预览卡独立 Canvas 用专用最高带（forge gui+50 基础上 +PreviewBandDelta=+30 → gui+80），
            // 恒高于资源选择器/AlertModal 的 gui+60 与精调面板 gui+50，不撞 ModalDelta 保留带。
            if (s_previewCanvasGo != null)
            {
                var pcanvas = s_previewCanvasGo.GetComponent<Canvas>();
                if (pcanvas != null)
                {
                    int ptarget = PhantomChoiceSorting.Raise(baseOrder.Value,
                        PhantomChoiceSorting.Margin + PhantomChoiceSorting.PreviewBandDelta,
                        PhantomChoiceSorting.Fallback + PhantomChoiceSorting.PreviewBandDelta);
                    if (pcanvas.sortingOrder != ptarget) pcanvas.sortingOrder = ptarget;
                }
            }
            // 26b：下拉浮层独立 Canvas 用更高带（预览 gui+80 基础上 +ModalDelta → gui+90），不被预览卡遮挡。
            RaiseDropdownCanvasSorting();
        }

        /// <summary>解析 InventoryGui 真实 Canvas sortingOrder（未就绪返回 null）；RaiseSortingAboveInventory 与下拉浮层共用。
        /// dd_uiprobe（B2）的 sortRel/sortOk 也读这一份，禁在探针里另写一份 invGui 层序解析。</summary>
        public static int? ResolveInvGuiSortingOrder()
        {
            var gui = InventoryGui.instance;
            if (gui == null) return null;
            Canvas guiCanvas = null;
            try { guiCanvas = gui.GetComponentInParent<Canvas>(); }
            catch (Exception e) { DouluoPlugin.Log.LogWarning("[SkillForge] invGui canvas resolve failed: " + e.Message); }
            return guiCanvas != null ? (int?)guiCanvas.sortingOrder : null;
        }

        /// <summary>下拉浮层 Canvas 动态抬升（建完后/展开前调用，随 InventoryGui sortingOrder 同步）。</summary>
        private static void RaiseDropdownCanvasSorting()
        {
            if (s_dropdownCanvasGo == null) return;
            var dcanvas = s_dropdownCanvasGo.GetComponent<Canvas>();
            if (dcanvas == null) return;
            int baseOrder = ResolveInvGuiSortingOrder() ?? PhantomChoiceSorting.Fallback;
            int dtarget = SkillForgeEditing.DropdownSortingTarget(baseOrder);
            if (dcanvas.sortingOrder != dtarget) dcanvas.sortingOrder = dtarget;
        }

        private static void Close()
        {
            if (s_confirmOverlay != null) s_confirmOverlay.gameObject.SetActive(false); // 25c D2：关闭时复位确认遮罩
            if (s_shareOverlay != null) s_shareOverlay.gameObject.SetActive(false); // 15a：关闭时复位分享码弹窗
            CloseDropdown(); // 26b：关闭面板收起下拉浮层
            ReleasePreviewRig();
            s_animLoopExpanded = false; // 动作循环单：关面板复位时间轴区展开态（克隆随 Release 销毁，无残留卡帧）
            DdAimFeedbackPreview.EndPreview(); // 21 单（05d 片）：关面板即结束瞄准预览（共用渲染通路）
            if (s_canvasGo != null) s_canvasGo.SetActive(false);
            if (s_previewCanvasGo != null) s_previewCanvasGo.SetActive(false);
            UiModalStack.Close(ModalId);
        }

        /// <summary>
        /// 21 单（05d 片）：编辑器瞄准反馈预览刷新——与运行时瞄准共用同一渲染通路
        /// （DdAimFeedbackPreview.BeginPreview/EndPreview；G16 PreCast 与编辑器都只经此通路）。
        /// 当前编辑定义降型编译成功且瞄准形态带形状时开始预览；无选择/编译失败 → 结束预览。
        /// 编辑器模态期驱动内自动走正前方回退落点（不查准星目标，只投范围投影）。
        /// </summary>
        private static void TryRefreshAimPreview()
        {
            try
            {
                var def = s_workbench != null ? s_workbench.EditorDefinition : null;
                if (def == null)
                {
                    DdAimFeedbackPreview.EndPreview();
                    return;
                }
                SkillPrimitivePlan plan;
                string compileError;
                if (!SkillDefV3Downcast.TryCompile(def, out plan, out compileError))
                {
                    DdAimFeedbackPreview.EndPreview();
                    return;
                }
                DdAimFeedbackPreview.BeginPreview(plan, Player.m_localPlayer);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 瞄准预览刷新失败：" + e.Message);
            }
        }

        // ============================================================================================
        // 22 单：预览克隆装配生命周期（打开重建快照，关闭释放零泄漏）
        // ============================================================================================

        private static void RebuildPreviewRig()
        {
            if (s_previewRaw == null) return;
            if (s_previewRig == null) s_previewRig = s_previewRaw.gameObject.AddComponent<PreviewCloneRig>();
            var p = Player.m_localPlayer;
            if (p == null)
            {
                s_previewRig.Release();
                SharedAnimRouter.ActiveRig = null;
                RefreshAnimLoopPreviewEnable(); // 动作循环单：克隆装配变化后刷新预览按钮启停
                return;
            }
            s_previewRig.Init(s_previewRaw, p);
            SharedAnimRouter.ActiveRig = s_previewRig;
            RefreshAnimLoopPreviewEnable(); // 动作循环单：克隆装配变化后刷新预览按钮启停（克隆缺失→置灰不回落玩家）
        }

        private static void ReleasePreviewRig()
        {
            if (s_previewRig != null) s_previewRig.Release();
            SharedAnimRouter.ActiveRig = null;
        }

        /// <summary>背包隐藏（InventoryGui.Hide）时关闭并出栈（幂等）。</summary>
        public static void HideIfOpen()
        {
            Close();
        }

        private static void OnSaveAs()
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null)
            {
                if (s_lintText != null) SetLintText("未选择模板，无法另存为");
                return;
            }
            // 15a：创造提交授权（三级权限 + 14 治理闸钩子；拒绝回可直接展示的人话文案）
            string denyReasonText;
            if (!TryAuthorizeCreation(out denyReasonText))
            {
                if (s_lintText != null) SetLintText(denyReasonText);
                return;
            }
            var report = SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions());
            if (!report.CanSave)
            {
                ShowSaveInterception(report);
                return;
            }
            // F11：伤害拆散合计≠100% 拦保存（尘批准；红字提示，与 lint 红码同口径拦）
            string compositionBlock = ForgePanelLayerNav.CompositionSaveBlockReason(def);
            if (compositionBlock != null)
            {
                if (s_lintText != null)
                {
                    s_lintText.richText = true;
                    string red = DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed);
                    SetLintText("<color=" + red + ">保存被拦截：" + compositionBlock + "</color>");
                }
                return;
            }
            var existing = s_workbench.CollectTemplateIds();

            // 快照深拷贝：另存为后的模板不随后续编辑变化（Core SaveAsTemplate 为引用传递，快照在此层做）
            SkillDefV3 snapshot;
            try
            {
                string json = SkillDefV3Json.Serialize(def);
                string snapErr;
                if (!SkillDefV3Json.TryDeserialize(json, out snapshot, out snapErr))
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 另存为快照解析失败：" + snapErr);
                    if (s_lintText != null) SetLintText("另存为失败：快照解析失败");
                    return;
                }
            }
            catch (ArgumentException e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 另存为序列化失败：" + e.Message);
                if (s_lintText != null) SetLintText("另存为失败：定义含非法数值");
                return;
            }

            string error;
            var template = SkillForgeEditing.SaveAsTemplate(snapshot, existing, out error);
            if (template == null)
            {
                if (s_lintText != null) SetLintText("另存为失败：" + (error ?? "未知错误"));
                return;
            }
            if (!s_workbench.AddTemplate(template))
            {
                if (s_lintText != null) SetLintText("另存为失败：模板 ID 冲突");
                return;
            }
            // R3-b/C09：模板落盘（一模板一文件，BepInEx/config/skillforge-templates/），重启后由 LoadSavedTemplates 读回。
            // 落盘失败不回滚内存态：本次会话照常可用，只在提示栏说清「仅本次会话」，不静默假装成功。
            bool persisted = SkillForgeTemplateStore.Save(template);
            RefreshCategoryButtons();
            RebuildTemplateList();
            if (s_lintText != null)
            {
                SetLintText(persisted
                    ? "✓ 已另存为模板 " + template.Id
                    : "✓ 已另存为模板 " + template.Id + "（仅本次会话：模板文件写入失败，详见日志）");
            }
        }

        // ============================================================================================
        // 片 2′（2026-12-07 换皮）：复制为自定义
        // ============================================================================================

        /// <summary>
        /// 「复制为自定义」（规格 §片 2.1 + §8 P0-6）：把**当前编辑定义**深拷贝 → 换 <c>dd_custom_*</c> 身份 →
        /// 落编辑区（走与「选模板」同一套复位通路），随后由玩家自己点既有的「保存到库」完成入库。
        /// <para>
        /// <b>为什么这里不写盘、也不调 <c>TryAuthorizeCreation</c></b>：复制只是编辑区动作（不产生任何持久化），
        /// 权限闸（三级权限）/ 治理闸 / 两道 lint 全部留在玩家随后点的那次「保存到库」上（§8 P0-6-1）——
        /// 这样天然**不新增第 5 处 `LintForEdit` 调用**（<c>BatchBUiSmallTests</c> 锁死面板恰 4 处该形态）。
        /// 「当前是否允许编辑」的口径与 <see cref="OnSelectTemplate"/> 一致：只看 workbench / 编辑定义是否就绪。
        /// </para>
        /// <para>
        /// 深拷贝走 <c>SkillDefV3Json</c> 往返（与 <see cref="OnSaveAs"/> 快照同一契约：NaN / Infinity 时 Serialize 抛
        /// <c>ArgumentException</c>，此处收口成人话状态栏，不崩面板）。
        /// </para>
        /// </summary>
        private static void OnCopyAsCustom()
        {
            if (s_workbench == null) return;
            var source = s_workbench.EditorDefinition;
            if (source == null)
            {
                if (s_lintText != null) SetLintText("未选择模板，无法复制为自定义");
                return;
            }
            // 片 5c（H10/Q13）：独特技不开放复制——**复制前判源 id**（复制出的 dd_custom_ 新 id 不拦）。
            // 复制本身不落盘（权限代价在随后那次「保存到库」），但独特技黑名单是「身份面」禁忌
            // 而与权限档无关：房主/管理员也不得复制（Q13 不开放修改/复制/导出）。
            if (ForgeUniqueSkillCatalog.IsUnique(source.SkillId))
            {
                if (s_lintText != null) SetLintText(L.T(ForgeUniqueSkillCatalog.LockReasonKey));
                return;
            }
            SkillDefV3 copy;
            try
            {
                string json = SkillDefV3Json.Serialize(source);
                string parseError;
                if (!SkillDefV3Json.TryDeserialize(json, out copy, out parseError) || copy == null)
                {
                    if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 复制为自定义深拷贝失败：" + parseError);
                    if (s_lintText != null) SetLintText("复制失败：定义往返解析失败");
                    return;
                }
            }
            catch (ArgumentException e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 复制为自定义序列化失败：" + e.Message);
                if (s_lintText != null) SetLintText("复制失败：定义含非法数值");
                return;
            }
            // 身份三件改写（skill_id / variant_group+shared_for / enabled=false）单源在 Core（可 xUnit 逐条断言）
            string newId = SkillForgeCopyAsCustom.ApplyCustomIdentity(copy, CollectExistingSkillIds(), SkillOwnerIdentity.LocalOwnerId());
            s_workbench.ApplyEditorDefinition(copy);
            // 4 落编辑区：与「选模板」同一套复位（阶段存在 / 选中卡片 / 草稿槽 / 时间轴 / 历史 / 右栏重建 / 瞄准预览）
            ResetEditorForDefinition(copy);
            TryRefreshAimPreview();
            if (s_lintText != null)
            {
                s_lintText.richText = true;
                // 2026-12-07 换皮片 2′ 补审 P1-3：成功提示必须**追加**在 lint 结论之后，不得整段覆盖——
                // ResetEditorForDefinition 内部已跑过 RebuildLint，共享哨兵模板副本会出 shared_for_required 红；
                // 旧实现用一句「✓ 已复制为…」把它盖掉，玩家看不到「这份副本存不了」，直到点保存才被 lint 拦下。
                // 2026-12-07 补审 P1-4：源技是 random_variant（库内 W10_A01a~d / W10_A05a~d 共 8 条）时补一句
                // 「元素已固定」——复制口径也清变体组（§8 P0-6-4），副本不再重掷元素，不说清楚玩家会当成 bug。
                // 文案与拼接均走 Core 单源（可 xUnit 断言），面板只管取当前 lint 原文。
                SetLintText(SkillForgeEditing.AppendLintNotice(
                    s_lintText.text,
                    SkillForgeCopyAsCustom.CopySuccessNotice(newId, source.RandomVariant,
                        SkillForgeCopyAsCustom.HasLockedPassiveStat(copy))));
            }
        }

        /// <summary>
        /// 防撞面 = 目录内全部定义 id + 定义库磁盘真值 id。
        /// 为何两边都要：目录只装「过了 lint 门」的存量件（<c>LoadSavedCustoms</c> 红件跳过），磁盘上被拦下的坏件
        /// 仍是「已被占用的 id」——漏算它们会让复制出的 id 与库里存量重名，保存时静默覆盖玩家旧作品。
        /// </summary>
        private static HashSet<string> CollectExistingSkillIds()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (s_workbench != null)
            {
                var library = s_workbench.CollectLibraryDefs();
                for (int i = 0; i < library.Count; i++)
                {
                    var def = library[i];
                    if (def != null && !string.IsNullOrEmpty(def.SkillId)) set.Add(def.SkillId);
                }
            }
            var saved = SkillForgeLibraryStore.LoadAll();
            for (int i = 0; i < saved.Count; i++)
            {
                var def = saved[i];
                if (def != null && !string.IsNullOrEmpty(def.SkillId)) set.Add(def.SkillId);
            }
            return set;
        }

        // ============================================================================================
        // 刷新：类别索引 → 模板列表 → 右栏卡片流 + 基础档
        // ============================================================================================

        private static void Refresh()
        {
            RefreshCategoryButtons();
            RebuildTemplateList();
            RefreshEditor();
        }

        private static void RefreshCategoryButtons()
        {
            for (int i = 0; i < s_categoryBtns.Count; i++)
            {
                var btn = s_categoryBtns[i];
                if (btn == null) continue;
                var label = btn.GetComponentInChildren<TMP_Text>();
                string text = i == 0
                    ? "全部 " + s_workbench.CountAll
                    : SkillForgeCategoryLabels.ToLabel(SkillForgeCategoryLabels.All[i - 1]) + " "
                        + s_workbench.CountInCategory(SkillForgeCategoryLabels.All[i - 1]);
                if (label != null) label.text = text;
                bool selected = IsCategorySelected(i);
                btn.interactable = !selected;
            }
        }

        private static bool IsCategorySelected(int buttonIndex)
        {
            if (buttonIndex == 0) return !s_workbench.CategoryFilter.HasValue;
            return s_workbench.CategoryFilter.HasValue
                && s_workbench.CategoryFilter.Value == SkillForgeCategoryLabels.All[buttonIndex - 1];
        }

        private static void OnSearchChanged()
        {
            if (s_workbench == null) return;
            s_workbench.SearchText = s_searchField != null ? s_searchField.text : "";
            ResetTemplatePage();   // 片 1b：换了筛选词就从第 1 页重新看（否则会停在旧页的空尾）
            RebuildTemplateList();
        }

        private static void OnPagePrev()
        {
            if (s_workbench == null) return;
            var all = s_workbench.Query();
            int next = SkillForgeListPaging.ClampPage(s_templatePage - 1, all.Count);
            if (next == s_templatePage) return;      // 已到首页：无操作
            s_templatePage = next;
            RebuildTemplateList();
        }

        private static void OnPageNext()
        {
            if (s_workbench == null) return;
            var all = s_workbench.Query();
            int next = SkillForgeListPaging.ClampPage(s_templatePage + 1, all.Count);
            if (next == s_templatePage) return;      // 已到末页：无操作
            s_templatePage = next;
            RebuildTemplateList();
        }

        /// <summary>页码复位（筛选/搜索/新增模板后从第 1 页看起）。</summary>
        private static void ResetTemplatePage()
        {
            s_templatePage = 0;
        }

        private static void OnCategoryClicked(int buttonIndex)
        {
            if (s_workbench == null) return;
            if (buttonIndex == 0) s_workbench.CategoryFilter = null;
            else s_workbench.CategoryFilter = SkillForgeCategoryLabels.All[buttonIndex - 1];
            RefreshCategoryButtons();
            ResetTemplatePage();   // 片 1b：换类目回到第 1 页（共 1082 条时旧页码在新筛选下无意义）
            RebuildTemplateList();
        }

        private static void RebuildTemplateList()
        {
            for (int i = 0; i < s_previewRows.Count; i++)
            {
                if (s_previewRows[i] != null && s_previewRows[i].Root != null)
                    UnityEngine.Object.Destroy(s_previewRows[i].Root.gameObject);
            }
            s_previewRows.Clear();
            if (s_templateScroll == null || s_templateScroll.content == null || s_workbench == null) return;

            // 片 1b（§8 P0-8）：目录换轨后 ≈1082 行，逐条建行（每行 ≈ 10 个 GameObject）且每次按键都重建
            // ⇒ 一次按键上万个物体。这里只渲**当前页**（默认 60 条），页码过 ClampPage 保证永不越界。
            // 筛选语义（Query）一个字未改：变更的只是「渲染子集」，完整结果仍在 all 里。
            var all = s_workbench.Query();
            s_templatePage = SkillForgeListPaging.ClampPage(s_templatePage, all.Count);
            var pageRows = SkillForgeListPaging.PageSlice(all, s_templatePage);
            for (int i = 0; i < pageRows.Count; i++)
            {
                var row = BuildPreviewRow(s_templateScroll.content, "TplRow" + i, pageRows[i]);
                s_previewRows.Add(row);
            }
            RefreshPageFooter(all.Count);
            // 翻页/改筛选后回顶部：不清的话新一页会从上一页的滚动位置开始看（凭空少看几行）。
            if (s_templateScroll != null) s_templateScroll.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// 页脚刷新（只刷页码文本）。两枚按钮刻意**恒可点**（interactable 恒 true，边界由 ClampPage 夹持成无操作）：
        /// 置灰会让探针在边界看到 act=0，而 <c>enabled_conditional</c> 那套白名单锁与宿主 conditional 近似支又得同步改，
        /// 收益不抵风险；页码文本「第 1/19 页」已把位置说清楚（且分页本身也让左栏不再需要硬滚 1082 行）。
        /// </summary>
        private static void RefreshPageFooter(int total)
        {
            if (s_pageLabel != null) s_pageLabel.text = SkillForgeListPaging.PageLabel(s_templatePage, total);
            if (s_pagePrevBtn != null) s_pagePrevBtn.interactable = true;
            if (s_pageNextBtn != null) s_pageNextBtn.interactable = true;
        }

        private static PreviewRow BuildPreviewRow(RectTransform content, string name, SkillTemplate template)
        {
            var row = new PreviewRow();
            const float rowH = 64f;
            row.Root = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            row.Root.sizeDelta = new Vector2(0f, rowH);
            var le = row.Root.gameObject.AddComponent<LayoutElement>();
            le.minHeight = rowH;
            le.preferredHeight = rowH;

            row.Bg = DdUiKit.NewImage(row.Root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.NativePalette.CardGlassFill, DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);   // r28：玻璃卡（行底）
            row.Bg.rectTransform.anchorMin = Vector2.zero;
            row.Bg.rectTransform.anchorMax = Vector2.one;
            row.Bg.rectTransform.offsetMin = Vector2.zero;
            row.Bg.rectTransform.offsetMax = Vector2.zero;

            var card = SkillForgeWorkbench.BuildPreview(template);

            // F11 第 12 条：模板来源三态（内置/本地/服务器）——服务器命中世界注册表（房主 s_server / 客机服务器清单）。
            // 本地可自删（走本地库 store）；服务器（云端）玩家不可删（删除钮置灰，仅房主可在技能库治理面板移除）。
            string originSkillId = template != null && template.Definition != null ? template.Definition.SkillId : "";
            bool inServerRegistry = !string.IsNullOrEmpty(originSkillId) && SkillRegistrySyncRuntime.IsInServerRegistry(originSkillId);
            SkillTemplateOrigin origin = SkillTemplateOriginRules.Resolve(template, inServerRegistry);
            // B7（D10 / spec §7.3）：该条是否确实来自客机只读缓存（仅客机有缓存 ⇒ 房主不会看到下载到本地钮）
            SkillDefV3 cachedDefForRow = null;
            bool fromClientCache = !string.IsNullOrEmpty(originSkillId) && SkillRegistrySyncRuntime.ClientCache.TryGet(originSkillId, out cachedDefForRow);

            // 2026-12-08 清账：左栏卡片不再有图标位。旧版这里是 40×40 类别色底图标占位框 +
            // IconLabel 图标名文字，但 def.Icon 全库 1082 条（含 showcase 33 条）全空 ⇒ 框永远空着，
            // 只是暗示「这里将来会有图标」的死控件。图标字段本身零运行时消费（HUD 无渲染路径），
            // 所以框、文字、ShortIconLabel、CategoryColor 一并摸除，文本区收回左侧 8px 内边距。

            row.Name = DdUiKit.NativeText(row.Root, "Name", new Vector2(8f, 4f), new Vector2(180f, 18f),
                12, DdUiKit.NativePalette.ActiveText, TextAnchor.MiddleLeft, false);
            if (row.Name != null)
            {
                row.Name.text = card.Name;
                row.Name.enableAutoSizing = false;
                row.Name.textWrappingMode = TextWrappingModes.NoWrap;
                row.Name.overflowMode = TextOverflowModes.Ellipsis;
            }

            row.Budget = DdUiKit.NativeText(row.Root, "Budget", new Vector2(6f, 4f), new Vector2(200f, 18f),
                11, DdUiKit.NativePalette.Num, TextAnchor.MiddleRight, false);
            if (row.Budget != null)
            {
                // 积分片 a（R5 中间态）：卡片预算行改叫「剩余积分」（可负；负值同数字前带 − 号）。
                row.Budget.text = "剩余积分 " + card.Budget.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
                row.Budget.rectTransform.anchorMin = new Vector2(0f, 1f);
                row.Budget.rectTransform.anchorMax = new Vector2(1f, 1f);
                row.Budget.rectTransform.pivot = new Vector2(1f, 1f);
                row.Budget.rectTransform.offsetMin = new Vector2(8f, -22f);
                row.Budget.rectTransform.offsetMax = new Vector2(-8f, -4f);
            }

            row.Preview = DdUiKit.NativeText(row.Root, "Preview", new Vector2(8f, 26f), new Vector2(210f, 34f),
                10, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
            if (row.Preview != null)
            {
                row.Preview.text = card.Preview;
                // 片 5c（H10/M2）：独特技**左栏只读标记**（非隐藏——隐藏会改「共 X 条」计数与目录锁，
                // 玩家也看不到「这是独特技、工坊不开放修改」的说明）。标记进 Preview 首行，零新控件/零新锚。
                if (ForgeUniqueSkillCatalog.IsUnique(template != null && template.Definition != null
                        ? template.Definition.SkillId
                        : (template != null ? template.Id : null)))
                {
                    row.Preview.text = "【独特技·只读】" + row.Preview.text;
                }
                // F11：来源标签（左栏每项）——本地 / 服务器 / 内置
                row.Preview.text = SkillTemplateOriginRules.RowTag(origin) + row.Preview.text;
                row.Preview.enableAutoSizing = false;
                row.Preview.textWrappingMode = TextWrappingModes.Normal;
                row.Preview.overflowMode = TextOverflowModes.Ellipsis;
                row.Preview.rectTransform.anchorMin = new Vector2(0f, 1f);
                row.Preview.rectTransform.anchorMax = new Vector2(1f, 1f);
                row.Preview.rectTransform.pivot = new Vector2(0f, 1f);
                row.Preview.rectTransform.offsetMin = new Vector2(8f, -56f);
                float previewRightPad = SkillTemplateOriginRules.ShowsDeleteButton(origin) ? -82f : -8f;
                // B7（D10）：来源=服务器缓存的条目多一颗「下载到本地」钮（在删除钮左侧）⇒ 预览区同步让位
                if (SkillTemplateOriginRules.ShowsSaveToLocalButton(origin, fromClientCache)) previewRightPad -= 78f;
                row.Preview.rectTransform.offsetMax = new Vector2(previewRightPad, -26f);
            }

            // F11：删除按钮按来源显隐/置灰＋提示——本地「删除」可点；服务器「仅房主可删」置灰不可点；内置不建按钮
            if (SkillTemplateOriginRules.ShowsDeleteButton(origin))
            {
                bool canDelete = SkillTemplateOriginRules.CanDeleteByPlayer(origin);
                Button deleteBtn = ForgeTab(row.Root, "DeleteBtn", SkillTemplateOriginRules.DeleteButtonLabel(origin),
                    new Vector2(0f, 1f), new Vector2(74f, 18f), 9, out TMP_Text _);
                if (deleteBtn != null)
                {
                    var deleteRt = deleteBtn.GetComponent<RectTransform>();
                    deleteRt.anchorMin = new Vector2(1f, 1f);
                    deleteRt.anchorMax = new Vector2(1f, 1f);
                    deleteRt.pivot = new Vector2(1f, 1f);
                    deleteRt.anchoredPosition = new Vector2(-6f, -42f);
                    deleteRt.sizeDelta = new Vector2(74f, 18f);
                    deleteBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    deleteBtn.interactable = canDelete;
                    // 2026-12-19 配色语义统一（尘拍方案 A）：本钮经 ForgeTab 创建 ⇒ 不可点态已是浅灰玻璃底 +
                    // 无框 + 淡灰字（不再需要 SetDisabledLookDim 单独打补丁）。
                    string deleteId = template.Id;
                    string deleteHint = SkillTemplateOriginRules.DeleteHint(origin);
                    deleteBtn.onClick.AddListener(delegate
                    {
                        if (!canDelete)
                        {
                            if (s_lintText != null) SetLintText(deleteHint);
                            return;
                        }
                        OnDeleteTemplate(deleteId);
                    });
                }
            }

            // B7（D10 / spec §7.3）：对来源 = 服务器只读缓存的定义显示「下载到本地」钮
            // （点击 → OnSaveCacheDefToLocal：撞老 id 拒绝并提示改名、禁覆盖；写口仍统一走 ApplyLocalLibraryChange）
            if (SkillTemplateOriginRules.ShowsSaveToLocalButton(origin, fromClientCache))
            {
                Button saveLocalBtn = ForgeTab(row.Root, "SaveLocalBtn", SkillTemplateOriginRules.SaveToLocalButtonLabel,
                    new Vector2(0f, 1f), new Vector2(74f, 18f), 9, out TMP_Text _);
                if (saveLocalBtn != null)
                {
                    var saveLocalRt = saveLocalBtn.GetComponent<RectTransform>();
                    saveLocalRt.anchorMin = new Vector2(1f, 1f);
                    saveLocalRt.anchorMax = new Vector2(1f, 1f);
                    saveLocalRt.pivot = new Vector2(1f, 1f);
                    saveLocalRt.anchoredPosition = new Vector2(-84f, -42f);
                    saveLocalRt.sizeDelta = new Vector2(74f, 18f);
                    saveLocalBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    string saveId = originSkillId;
                    saveLocalBtn.onClick.AddListener(delegate { OnSaveCacheDefToLocal(saveId); });
                }
            }

            row.Button = row.Root.gameObject.AddComponent<Button>();
            row.Button.targetGraphic = row.Bg;
            Color idle = DdUiKit.NativePalette.CardGlassFill;
            row.Button.colors = new ColorBlock
            {
                normalColor = idle,
                highlightedColor = new Color(Mathf.Min(1f, idle.r * 1.16f), Mathf.Min(1f, idle.g * 1.16f), Mathf.Min(1f, idle.b * 1.16f), idle.a),
                pressedColor = new Color(idle.r * 0.82f, idle.g * 0.82f, idle.b * 0.82f, idle.a),
                selectedColor = DdUiKit.NativePalette.TabGlassActive,
                disabledColor = idle,
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };
            string id = template.Id;
            row.Button.onClick.AddListener(delegate { OnSelectTemplate(id); });
            return row;
        }

        private static void OnSelectTemplate(string id)
        {
            if (s_workbench == null) return;
            if (SkillForgeModular.IsModuleTemplateId(id)) { OnSelectModule(id); return; }
            s_workbench.Select(id);
            // 26c C1：阶段存在从 def 派生（None 态=已删），保存再选回不复活
            ResetEditorForDefinition(s_workbench.EditorDefinition);
            TryRefreshAimPreview(); // 21 单（05d 片）：换模板即刷新瞄准形状预览
        }

        /// <summary>
        /// F11 第 12 条：删除左栏本地模板（二次确认：再点一次确认，3 秒窗）。
        /// 本地自删走本地库 store（SkillForgeLibraryStore.Delete）+ 本地模板文件（SkillForgeTemplateStore.Delete）+ 目录移除；
        /// 云端（世界注册表）模板玩家不可删——这里再兜一道拒绝（即使绕过置灰），只归房主技能库治理面板移除。
        /// </summary>
        private static void OnDeleteTemplate(string id)
        {
            if (s_workbench == null || string.IsNullOrEmpty(id)) return;
            SkillTemplate t = FindTemplateById(id);
            if (t == null) return;
            string skillId = t.Definition != null ? t.Definition.SkillId : "";
            bool inServer = !string.IsNullOrEmpty(skillId) && SkillRegistrySyncRuntime.IsInServerRegistry(skillId);
            SkillTemplateOrigin origin = SkillTemplateOriginRules.Resolve(t, inServer);
            if (!SkillTemplateOriginRules.CanDeleteByPlayer(origin))
            {
                if (s_lintText != null) SetLintText(SkillTemplateOriginRules.DeleteHint(origin));
                return;
            }
            if (!string.Equals(s_templateDeleteConfirmId, id, StringComparison.Ordinal)
                || s_templateDeleteConfirmAt < 0f
                || Time.time - s_templateDeleteConfirmAt > TemplateDeleteConfirmWindowSeconds)
            {
                s_templateDeleteConfirmId = id;
                s_templateDeleteConfirmAt = Time.time;
                string shownName = t.Definition != null && !string.IsNullOrEmpty(t.Definition.Name) ? t.Definition.Name : id;
                if (s_lintText != null) SetLintText(SkillTemplateOriginRules.DeleteHint(origin) + "——再点一次「删除」确认：" + shownName);
                return;
            }
            s_templateDeleteConfirmId = null;
            s_templateDeleteConfirmAt = -1f;
            bool removedDef = !string.IsNullOrEmpty(skillId) && SkillForgeLibraryStore.Delete(skillId);
            bool removedFile = SkillForgeTemplateStore.Delete(id);
            bool wasSelected = s_workbench.Selected != null && string.Equals(s_workbench.Selected.Id, id, StringComparison.Ordinal);
            bool removedFromCatalog = s_workbench.RemoveTemplate(id);
            if (wasSelected)
            {
                ResetEditorForDefinition(null);
                // 编辑区已空：直接收掉瞄准预览（不新增 TryRefreshAimPreview 六点挂接锚）
                DdAimFeedbackPreview.EndPreview();
            }
            RefreshCategoryButtons();
            RebuildTemplateList();
            if (s_lintText != null)
            {
                SetLintText(removedDef || removedFile || removedFromCatalog
                    ? "✓ 已删除本地模板 " + id + "（只删本地副本，不动服务器）"
                    : "删除失败：本地库/模板文件不可写");
            }
        }

        /// <summary>
        /// B7（D10 / spec §7.3 + P7 后半）：把客机只读缓存里来源 = 服务器的定义**显式**保存到自己本地定义库。
        /// P7：本地库已有同 skill_id（老 id / 撞名）⇒ 拒绝并提示改名，**禁覆盖**（覆盖会静默毁玩家作品）。
        /// 写口统一走 <see cref="SkillRegistryWriteService.ApplyLocalLibraryChange"/>（客机放行开关 = true）；
        /// 客机定义来源只读缓存 ⇒ 本会话玩法不变，保存结果只在自己开单机/当房主时可用。
        /// </summary>
        private static void OnSaveCacheDefToLocal(string skillId)
        {
            SkillDefV3 cached = null;
            if (string.IsNullOrEmpty(skillId) || !SkillRegistrySyncRuntime.ClientCache.TryGet(skillId, out cached) || cached == null)
            {
                if (s_lintText != null) SetLintText(SkillClientCacheSaveRules.NotInCacheRejectZh);
                return;
            }
            string rejectZh;
            bool existsInLocalLibrary = SkillForgeLibraryStore.Find(skillId) != null;
            if (!SkillClientCacheSaveRules.CanSaveToLocal(skillId, existsInLocalLibrary, out rejectZh))
            {
                if (s_lintText != null) SetLintText(rejectZh);
                return;
            }
            bool saved = false;
            SkillRegistryWriteService.ApplyLocalLibraryChange(SkillClientCacheSaveRules.ActionZh,
                delegate { saved = SkillForgeLibraryStore.Save(cached); }, true);
            if (s_lintText != null)
                SetLintText(saved ? SkillClientCacheSaveRules.SavedZh(skillId) : SkillClientCacheSaveRules.SaveFailedZh);
        }

        /// <summary>
        /// 换「编辑区定义」后的统一复位（单源）：阶段存在 / 选中效果块 / 选中卡片 / 添加行草稿槽 / 时间轴展开 / 历史 / 右栏重建。
        /// <para>
        /// 两个调用点：<see cref="OnSelectTemplate"/>（选模板）与 <see cref="OnCopyAsCustom"/>（复制为自定义）——
        /// 后者必须走**同一套**复位，否则副本会带着上一条模板的选中卡片/草稿槽/撤销栈（表现为“刚建的副本一撤销就跑回旧技能”）。
        /// 瞄准预览 <c>TryRefreshAimPreview()</c> 刻意**留在调用点**：它是“点击态挂接点”的源码锁锚（六点挂接必须直接可见）。
        /// </para>
        /// </summary>
        private static void ResetEditorForDefinition(SkillDefV3 def)
        {
            // 26c C1：阶段存在从 def 派生（None 态=已删），保存再选回不复活
            s_presence = SkillForgeStagePresence.FromDef(def);
            s_selectedPayloadIndex = -1; // 换模板收起展开的效果块
            s_selectedCard = SkillForgeCardKind.Common; // 23 单/P3c：换模板收起选中的卡片（回到基础卡）
            s_animLoopExpanded = false; // 动作循环单：换模板收起时间轴编辑区
            s_sessionOneShotAuthorEdited = false; // 紧跟小批③：新编辑会话，一次性缺省清零判据归零
            s_sessionDrainDefaultsHandled = false;
            s_compositionRowState.Clear(); // 增删段批：换定义/复制 = 新会话，拆散空行记忆整体清（脏行数不串到别的定义）
            ResetHistory();
            RefreshEditor();
        }

        /// <summary>选用模块模板（瞄准/投送/特殊机制）→ 添加对应阶段卡到当前编辑定义（非整体替换）。</summary>
        private static void OnSelectModule(string id)
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null)
            {
                if (s_lintText != null) SetLintText("请先选择从头设计或成品模板作为基底");
                return;
            }
            var kind = SkillForgeModular.ModuleStageOf(id);
            var module = FindTemplateById(id);
            if (!kind.HasValue || module == null || module.Definition == null)
            {
                if (s_lintText != null) SetLintText("模块模板缺失，无法添加阶段卡");
                return;
            }
            if (!SkillForgeModular.ApplyModule(def, s_presence, kind.Value, module.Definition))
            {
                if (s_lintText != null) SetLintText("模块阶段未知，无法添加");
                return;
            }
            s_selectedPayloadIndex = -1;
            s_selectedCard = kind.Value; // 添加后高亮新阶段卡，参数面板跟随
            AfterEdit(def, null);
            RefreshCardsAndLint();
        }

        private static SkillTemplate FindTemplateById(string id)
        {
            if (s_workbench == null || string.IsNullOrEmpty(id)) return null;
            var all = s_workbench.Templates;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] != null && string.Equals(all[i].Id, id, StringComparison.Ordinal)) return all[i];
            }
            return null;
        }

        private static void RefreshEditor()
        {
            if (s_workbench == null) return;

            var selected = s_workbench.Selected;
            if (s_editorName != null) s_editorName.text = selected != null ? "正在编辑：" + selected.Definition.Name : "未选择模板";

            // 批 C P3a（单档化）：档位切换器与主动/被动分流页签均已退役——
            // 当前技能类型由基础卡「技能类型」下拉（common.type meta 行）显示与修改，这里不再刷页签态。
            var editorDef = s_workbench.EditorDefinition;

            // R1d C02：空态引导与试放结果区解耦——引导可见性只看「是否选中模板」，不读 cfg 魂技工坊/显示试放按钮；
            // 试放结果区本体继续由 27 隐藏闸控制（下面不动）。
            // R1d-r3 双显修：引导文案唯一落点 = 卡片流区 s_emptyHint。试放结果区这里只清空，
            // 不再回显同一句引导——cfg=true 且未选中时此前两处同显，属于「复制」而非「位移」。
            bool hasSelection = selected != null;
            if (s_emptyHint != null) s_emptyHint.gameObject.SetActive(SkillForgeEmptyStateRules.IsHintVisible(hasSelection));
            if (s_trialResult != null) s_trialResult.text = "";
            RebuildCardFlow();
            RebuildParamPanel();
            RebuildLint();
            RefreshDescAndBudget();
            RefreshSaveButtonLabel(); // forge-audit §4.7：编辑定义（模板/复制/导入/撤销重做）变了 ⇒ 按 verdict 刷新保存按钮文案
        }

        // ============================================================================================
        // forge-audit §4.7（玩家侧）：保存按钮文案按 verdict 三态分叉
        //   · CanCreate（host/admin/服主审查关）⇒ 「提交服务器」（直入池）；
        //   · !CanCreate && CanSubmit（普通玩家 + 服主审查开）⇒ 「提交审核」（待审队列）；
        //   · !CanSubmit（独特技黑名单/矛盾输入）⇒ 保持「提交服务器」，点击时由 TryAuthorizeCreation 拒绝并出人话。
        // ============================================================================================

        /// <summary>
        /// forge-audit §4.7：只算权限 verdict（不跑治理闸）缓存进 <c>s_authorizeVerdict</c> 供按钮/完成文案读取。
        /// 符号取值与 <see cref="TryAuthorizeCreation"/> 逐字同源（禁漂移）；治理闸只在 TryAuthorizeCreation 跑，
        /// 本方法仅服务「事前看得见」的按钮文案刷新，故不重复跑闸。
        /// </summary>
        private static void RefreshAuthorizeVerdict()
        {
            try
            {
                bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
                bool isHost = isServer;
                var sm = Jotunn.Managers.SynchronizationManager.Instance;
                bool isAdmin = sm != null && sm.PlayerIsAdmin;
                bool allowPlayers = !SkillGovernanceConfig.HostReviewEnabled();
                string sourceSkillId = s_workbench != null && s_workbench.EditorDefinition != null
                    ? s_workbench.EditorDefinition.SkillId
                    : null;
                s_authorizeVerdict = ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers, sourceSkillId);
            }
            catch (Exception e)
            {
                s_authorizeVerdict = default;
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 创造权限判定失败：" + e.Message);
            }
        }

        /// <summary>保存按钮文案三态分叉（forge-audit §4.7；读取上一步缓存的 verdict）。</summary>
        private static void RefreshSaveButtonLabel()
        {
            if (s_saveBtnLabel == null) return;
            RefreshAuthorizeVerdict();
            if (s_authorizeVerdict.CanCreate)
            {
                s_saveBtnLabel.text = "提交服务器";
            }
            else if (s_authorizeVerdict.CanSubmit)
            {
                s_saveBtnLabel.text = L.T("forge_save_submit_review");
            }
            else
            {
                s_saveBtnLabel.text = "提交服务器"; // 独特技黑名单/矛盾输入：保持现状，点击时拒绝
            }
        }

        private static void RebuildCardFlow()
        {
            ProbeClearCardFamilyContainers(); // dd_uiprobe 波 2：卡片族容器与卡片流同批复位（防跨重建累积）
            if (s_cardContent == null) return;
            for (int i = s_cardContent.childCount - 1; i >= 0; i--)
            {
                var child = s_cardContent.GetChild(i);
                if (child != null) UnityEngine.Object.Destroy(child.gameObject);
            }

            var def = s_workbench.EditorDefinition;
            if (def == null) return;

            var cards = SkillForgeWorkbench.BuildCardFlow(def, s_presence); // 26c C1：模块化（缺瞄准/投送不渲染对应卡）
            const float cardW = 128f;
            const float cardH = 118f;
            const float arrowW = 18f;
            const float padX = 8f;
            const float padY = 6f;
            float x = padX;
            for (int i = 0; i < cards.Count; i++)
            {
                if (i > 0)
                {
                    var arrow = DdUiKit.NativeText(s_cardContent, "Arrow" + i, new Vector2(x + 1f, 8f), new Vector2(arrowW - 2f, cardH - 16f),
                        14, DdUiKit.NativePalette.Accent, TextAnchor.MiddleCenter, false);
                    if (arrow != null)
                    {
                        arrow.text = "→";
                        arrow.rectTransform.anchorMin = new Vector2(0f, 1f);
                        arrow.rectTransform.anchorMax = new Vector2(0f, 1f);
                        arrow.rectTransform.pivot = new Vector2(0f, 1f);
                        arrow.rectTransform.anchoredPosition = new Vector2(x + 1f, -8f);
                        arrow.rectTransform.sizeDelta = new Vector2(arrowW - 2f, cardH - 16f);
                    }
                    x += arrowW;
                }
                BuildFlowCard(s_cardContent, "Card" + i, new Vector2(x, padY), new Vector2(cardW, cardH), cards[i], cards[i].PayloadIndex);
                x += cardW;
            }
            float viewportH = s_cardScroll.viewport != null ? s_cardScroll.viewport.rect.height : cardH + padY * 2f;
            float contentW = Mathf.Max(s_cardScroll.viewport != null ? s_cardScroll.viewport.rect.width : RightW, x + padX);
            s_cardContent.sizeDelta = new Vector2(contentW, viewportH); // 对齐 viewport 高度，卡片底不裁
            RefreshAddPayloadGate(); // 5b-2：块数/触发形态变了 ⇒ ＋效果块置灰态与原因文案同批刷新
        }

        private static void BuildFlowCard(RectTransform parent, string name, Vector2 pos, Vector2 size, SkillForgeCardNode node, int payloadIndex)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            DdUiKit.NewImage(root, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 2f, size.y + 2f), DdUiKit.NativePalette.FrameWeak, DdUiKit.RoundSprite(4f), Image.Type.Sliced, false)
                .transform.SetAsFirstSibling();
            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                DdUiKit.NativePalette.CardGlassFill, DdUiKit.RoundSprite(4f), Image.Type.Sliced, false);   // r28：玻璃卡

            var kind = DdUiKit.NativeText(root, "Kind", new Vector2(6f, 4f), new Vector2(size.x - 12f, 16f),
                10, KindColor(node.Kind), TextAnchor.UpperCenter, false);
            if (kind != null) kind.text = KindLabel(node.Kind);

            var title = DdUiKit.NativeText(root, "Title", new Vector2(6f, 22f), new Vector2(size.x - 12f, 22f),
                12, DdUiKit.NativePalette.ActiveText, TextAnchor.MiddleCenter, false);
            if (title != null)
            {
                title.text = node.Title;
                title.enableAutoSizing = false;
                title.textWrappingMode = TextWrappingModes.NoWrap;
                title.overflowMode = TextOverflowModes.Ellipsis;
            }

            var summary = DdUiKit.NativeText(root, "Summary", new Vector2(6f, 48f), new Vector2(size.x - 12f, size.y - 54f - (payloadIndex >= 0 ? 22f : 0f)),
                10, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft, false);
            if (summary != null)
            {
                summary.text = node.Summary;
                summary.enableAutoSizing = false;
                summary.textWrappingMode = TextWrappingModes.Normal;
                summary.overflowMode = TextOverflowModes.Overflow;
            }

            // 23 单：所有卡（含固定阶段卡）都加本体点击 → 切换参数面板（子按钮 remove/move 各自优先）
            var selectBtn = root.gameObject.AddComponent<Button>();
            selectBtn.targetGraphic = bg;
            // 交互豁免：卡片本体点击切换属交互，Bg 需可被射线命中（forge 为模态，不重引 M6-08 挡背包）；装饰性 Frame/文本保持 false。
            bg.raycastTarget = true;
            // 选中卡视觉反馈（UX 重要）：selectedColor/highlightedColor 无选中态引擎不生效，改由 normalColor 直接着色，
            // 选中卡 bg 走 TabGlassActive 暖金玻璃，未选中卡 CardGlassFill；hover 仍 FrameHi。
            bool isSelected = IsCardSelected(node.Kind, payloadIndex);
            Color idleBg = DdUiKit.NativePalette.CardGlassFill;
            Color selectedBg = DdUiKit.NativePalette.TabGlassActive;
            Color normal = isSelected ? selectedBg : idleBg;
            bg.color = normal;
            selectBtn.colors = new ColorBlock
            {
                normalColor = normal,
                highlightedColor = DdUiKit.NativePalette.FrameHi,
                pressedColor = normal,
                selectedColor = selectedBg,
                disabledColor = idleBg,
                colorMultiplier = 1f,
                fadeDuration = 0.1f,
            };
            selectBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            SkillForgeCardKind selKind = node.Kind;
            int selIdx = payloadIndex;
            selectBtn.onClick.AddListener(delegate { OnSelectCard(selKind, selIdx); });
            s_cardSelectBtns.Add(selectBtn); // dd_uiprobe 波 2 族载体（forge.card{i}.select；0 基 = 卡流顺序）

            // 26c C1：所有卡（含瞄准/投送/钩子固定阶段卡）右上角删除按钮；payload 删效果块，固定阶段删阶段卡。
            var removeBtn = ForgeTab(root, "Remove", "×", new Vector2(size.x - 22f, 2f), new Vector2(18f, 18f), 12, out TMP_Text _);
            if (removeBtn != null)
            {
                removeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                // 片 5b-1：触发/被动卡是技能固有层（不能从定义里“删掉”——主动技总得有个触发时机），
                // 故不提供 ×（隐藏而非 disable：留着可点会发「该阶段卡已不存在」废话）。
                if (node.Kind == SkillForgeCardKind.Trigger || node.Kind == SkillForgeCardKind.Passive)
                {
                    removeBtn.gameObject.SetActive(false);
                }
                else if (payloadIndex >= 0)
                {
                    // R5（片 5b-2）：特殊机制块只读——禁删（隐藏 ×；块序=执行序也不可移，见 CanMovePayload）
                    if (SkillForgeEditing.IsLockedPayloadBlock(s_workbench != null ? s_workbench.EditorDefinition : null, payloadIndex))
                    {
                        removeBtn.gameObject.SetActive(false);
                    }
                    else
                    {
                        int idx = payloadIndex;
                        removeBtn.onClick.AddListener(delegate { OnRemovePayload(idx); });
                    }
                }
                else
                {
                    SkillForgeCardKind stageKind = node.Kind;
                    removeBtn.onClick.AddListener(delegate { OnRemoveStageCard(stageKind); });
                }
            }
            s_cardRemoveBtns.Add(removeBtn); // dd_uiprobe 波 2 族载体（forge.card{i}.remove；互斥双注册共用此实例）

            if (payloadIndex >= 0)
            {
                // 22 单：效果块序号徽标（1/2 便于互换辨认）
                var badge = DdUiKit.NativeText(root, "Badge", new Vector2(2f, 2f), new Vector2(18f, 14f),
                    10, DdUiKit.NativePalette.Num, TextAnchor.MiddleCenter, false);
                if (badge != null) badge.text = (payloadIndex + 1).ToString();

                var def = s_workbench != null ? s_workbench.EditorDefinition : null;
                var leftBtn = ForgeTab(root, "MoveL", "←", new Vector2(6f, size.y - 22f), new Vector2(34f, 16f), 11, out TMP_Text leftLabel);
                if (leftBtn != null)
                {
                    leftBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    int idx = payloadIndex;
                    leftBtn.onClick.AddListener(delegate { OnMovePayload(idx, idx - 1); });
                    bool canLeft = SkillForgeEditing.CanMovePayload(def, idx, -1);
                    leftBtn.interactable = canLeft; // 23 单：到头/单载荷置灰
                    ApplyMoveArrowStyle(leftBtn, leftLabel, canLeft); // 22 单：禁用箭头降 alpha 可辨
                }
                s_cardMoveLeftBtns.Add(leftBtn); // dd_uiprobe 波 2 族载体（forge.card{i}.movel；仅载荷卡，0 基 = 载荷序）
                var rightBtn = ForgeTab(root, "MoveR", "→", new Vector2(size.x - 40f, size.y - 22f), new Vector2(34f, 16f), 11, out TMP_Text rightLabel);
                if (rightBtn != null)
                {
                    rightBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    int idx = payloadIndex;
                    rightBtn.onClick.AddListener(delegate { OnMovePayload(idx, idx + 1); });
                    bool canRight = SkillForgeEditing.CanMovePayload(def, idx, 1);
                    rightBtn.interactable = canRight; // 23 单：到头/单载荷置灰
                    ApplyMoveArrowStyle(rightBtn, rightLabel, canRight); // 22 单：禁用箭头降 alpha 可辨
                }
                s_cardMoveRightBtns.Add(rightBtn); // dd_uiprobe 波 2 族载体（forge.card{i}.mover；同上）
            }

            // 批 C P4（必填禁保存）：本卡有必填红 ⇒ 卡片上沿中央打红点（卡片是入口，点它才看得到「缺：X」）。
            BuildRequiredCardDot(root, node.Kind, payloadIndex);
        }

        /// <summary>
        /// 22 单：排序箭头置灰可辨——禁用时改真灰底（NativeTab 禁用默认=选中底色会混淆）+ 箭头文字降 ~40% alpha。
        /// alpha 契约在 ForgePreviewRules.MoveArrowAlpha（纯核心 xUnit）。
        /// </summary>
        private static void ApplyMoveArrowStyle(Button btn, TMP_Text label, bool canMove)
        {
            if (btn == null) return;
            var colors = btn.colors;
            colors.disabledColor = DdUiKit.NativePalette.DisabledBg;
            btn.colors = colors;
            if (label != null)
            {
                Color c = canMove ? DdUiKit.NativePalette.TabIdleText : DdUiKit.NativePalette.DisabledText;
                c.a = ForgePreviewRules.MoveArrowAlpha(canMove);
                label.color = c;
            }
        }

        private static void RebuildParamPanel()
        {
            CloseDropdown(); // 26b：重建参数面板时收起已展开的下拉浮层
            // 动作循环单：旧时间轴区单独销毁（不在 s_controlRows 里，防重建堆叠）；重建=退出冻结预览，克隆体回常态防残留卡帧
            if (s_animLoopArea != null && s_animLoopArea.Root != null)
            {
                UnityEngine.Object.Destroy(s_animLoopArea.Root.gameObject);
            }
            s_animLoopArea = null;
            s_animLoopRowLabel = null;
            s_animLoopToggleBtn = null;
            s_animLoopToggleLabel = null;
            s_animLoopAction = null;
            if (s_previewRig != null) s_previewRig.EndFreeze();
            for (int i = 0; i < s_controlRows.Count; i++)
            {
                if (s_controlRows[i] != null && s_controlRows[i].Root != null)
                    UnityEngine.Object.Destroy(s_controlRows[i].Root.gameObject);
            }
            s_controlRows.Clear();
            s_limitHintRows.Clear(); // 2026-12-08：校验行的 TMP_Text 随 s_controlRows 同批销毁 ⇒ 槽位必须同步清空（防悬垂引用）
            s_requiredCardHints.Clear(); // UX 批 D-21：卡级「缺：X」行随 s_controlRows 同批销毁 ⇒ 登记表必须同步清空（防悬垂引用）
            ProbeClearParamFamilyContainers(); // dd_uiprobe 波 2：参数面板 32 族容器与 s_controlRows 同批复位
            if (s_paramScroll == null || s_paramScroll.content == null || s_workbench == null) return;

            var def = s_workbench.EditorDefinition;
            if (def == null) return;

            // 27 单 C1：武魂下拉常驻参数面板顶部（不受档位/卡片选中影响；保存要指定武魂，入口不再藏）
            SkillDefFieldMeta wuhunMeta;
            if (SkillDefFieldMetaTable.TryGet("wuhun_id", out wuhunMeta))
            {
                var wc = SkillForgeFieldControls.BuildControl(wuhunMeta, SkillForgeFieldAccess.GetValue(def, "wuhun_id"));
                BuildControlRow(s_paramScroll.content, "WuhunRow", wc);
            }

            // 批 C P1（2026-12-11 死字段清理）：署名（author）改**只读展示**——它由服务器保存时自动写入
            // （SkillRegistryWriteService 用 actorName 复写 def.Author），面板手改必被覆盖 ⇒ 撤输入框，
            // 只留一行只读展示（真源仍是 def.Author，数据层/序列化一字未动）。
            if (SkillForgeFieldLayering.IsReadOnlyDisplay("author"))
            {
                string authorNow = def.Author == null ? "" : def.Author.Trim();
                BuildHintRow(s_paramScroll.content, "AuthorReadOnlyRow",
                    "署名（服务器保存时自动写入，只读）：" + (authorNow.Length == 0 ? "（尚未署名）" : authorNow));
            }

            // 23 单：选中卡片展开对应参数组（固定阶段卡也可点切换；payload 下标越界自动复位到顶层）。
            // 单源分派：ParamGroupOf/ParamDictPrefixOf（Core 真源），Panel 不自己 if/else 五类。
            if (s_selectedCard.HasValue)
            {
                var group = SkillForgeEditing.ParamGroupOf(s_selectedCard.Value);
                switch (group)
                {
                    case SkillForgeEditing.SkillForgeParamGroup.Payload:
                        if (s_selectedPayloadIndex < 0 || def.Payloads == null || s_selectedPayloadIndex >= def.Payloads.Count)
                        {
                            s_selectedCard = SkillForgeCardKind.Common; // 块下标越界 ⇒ 回到基础卡
                            s_selectedPayloadIndex = -1;
                        }
                        else
                        {
                            // 批 C P3c（撤专家 raw）：效果块**只有一个渲染器**——meta 五层版。
                            // 旧字典编辑器（BuildPayloadEditor/BuildPayloadScaleRow/BuildPayloadParamRow）已整簇删除，
                            // 连带它的「添加任意参数行」入口（额外键改成只读摘要，见 BuildPayloadMetaEditor 尾部）。
                            BuildPayloadMetaEditor(s_paramScroll.content, def, s_selectedPayloadIndex);
                            return;
                        }
                        break;
                    case SkillForgeEditing.SkillForgeParamGroup.TargetingParams:
                    case SkillForgeEditing.SkillForgeParamGroup.DeliveryParams:
                        {
                            // 批 C P3c（撤专家 raw）：瞄准/投送**只有一个渲染器**——meta 五层版
                            //（BuildStageParamEditor / BuildDictParamRow / BuildLifetimeHybridRow 已整簇删除）。
                            string metaLayer = s_selectedCard.Value == SkillForgeCardKind.Targeting
                                ? ForgeFieldMetaTable.LayerTarget
                                : ForgeFieldMetaTable.LayerDeliveryCommon;
                            BuildMetaLayerEditor(s_paramScroll.content, def, metaLayer);
                            return;
                        }
                    case SkillForgeEditing.SkillForgeParamGroup.TriggerParams:
                        // 片 5b-1：触发层没有旧字典编辑器（v3 的 trigger 是派生值）⇒ 始终走 meta 渲染器。
                        BuildMetaLayerEditor(s_paramScroll.content, def, ForgeFieldMetaTable.LayerTrigger);
                        return;
                    case SkillForgeEditing.SkillForgeParamGroup.PassiveLayer:
                        // 片 5b-1 收口 D-1：被动层露「生效条件 + 血量阈值」（FieldsOf 已剔除 PassiveEffectDynamic 未接线两行）；
                        // 属性多行由本卡动态行承接（5b-2 接线：TryReadPassiveEffect/TryWritePassiveEffect），
                        // 撤顶层后不再有第二个「passive_effects 文本编辑器」入口（旧字典编辑器已随 P3c 删除）。
                        BuildMetaLayerEditor(s_paramScroll.content, def, ForgeFieldMetaTable.LayerPassive);
                        // 批 C P3c：被动容器三键（被动模式 / 触发几率 / 内置冷却）的家。撤顶层前它们只在平铺列表里有行，
                        // 撤掉后「被动模式」会失去唯一入口（新建被动永远设不成事件型）⇒ 搬到本卡。
                        BuildPassiveContainerRows(s_paramScroll.content, def);
                        BuildHintRow(s_paramScroll.content, "PassiveHint",
                            "这里配「什么时候生效」（生效条件 + 血量阈值）与「加什么属性」（属性行可多行，写即生效）；"
                            + ForgePanelLayerNav.PassiveNoEffectBlockReason + "。");
                        return;
                    case SkillForgeEditing.SkillForgeParamGroup.CommonLayer:
                        // 批 C P3a 单档化：基础卡 = common 参数 + 根层区段 + 身份组 + 演出组（默认视图）。
                        BuildCommonCardEditor(s_paramScroll.content, def);
                        return;
                    case SkillForgeEditing.SkillForgeParamGroup.SpecialHandler:
                        BuildHandlerEditor(s_paramScroll.content, def);
                        return;
                    // 2026-12-08 清账：相位卡已撤（BuildCardFlow 不再产 Phase 卡）⇒
                    // SkillForgeParamGroup.PhaseHooks 永远不会被选中，本 switch 不再需要相位分支；
                    // 只读摘要（原卡片落点）随之整块删除。
                    // 批 C P1（2026-12-11）：连死代码编辑器 BuildPhaseHooksEditor 也一并删了（不再留无入口的方法体）；
                    // 行构建/探针载体（BuildPhaseHookRow / s_phaseBtns 族）仍按路径 A 保留（删它们要先动 dd_uiprobe 族）。
                }
            }

            // 批 C P3c（2026-12-11 单档化收官）：**顶层平铺字段列表整块撤除**。
            // 撤掉的是三层东西（都在本轮有唯一的家，见 Core 单源 SkillForgeFieldHomes）：
            //   ① CollectTopLevel 收集（75 键平铺）+ 逐行 BuildControlRow；
            //   ② 字段级诚实提示行 BuildFieldWarningRow / targeting=none 条件提示（已改挂各字段真渲染点：
            //      BuildControlRow 内逐行挂 TextOf，targeting 提示挂目标卡，attack_pct 提示挂被动动态行段头）；
            //   ③ dmg_scale 三态插点（P3a 已搬进基础卡 BuildCommonDmgScaleRow，这里这份是重复的旧插点）。
            // 卡片 switch 的每个 case 都提前 return ⇒ 走到这里只可能是「无卡」态；而 P3c 已把默认态与
            // 「收起」态都钉成基础卡（裁决①a）⇒ 本函数体到此结束，不存在第二条渲染路径。
        }

        private static void BuildControlRow(RectTransform content, string name, SkillForgeControl control)
        {
            var row = new ControlRow { Field = control.Field, Control = control };
            const float rowH = ParamPanelRowHeight; // R1d C01：行高与视口核算常量同源（原来是局部 26f 字面量）
            row.Root = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            row.Root.sizeDelta = new Vector2(0f, rowH);
            var le = row.Root.gameObject.AddComponent<LayoutElement>();
            le.minHeight = rowH;
            le.preferredHeight = rowH;

            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, rowH - 8f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            // v3.2 第 5 步：未实装顶层行标记（设计稿 §6.2；清单单源 SkillForgeEditing.SkillForgeUnimplemented）
            bool unimplementedTopLevel =
                SkillForgeEditing.SkillForgeUnimplemented.SurfaceOf(control.Field)
                == SkillForgeEditing.SkillForgeUnimplementedSurface.TopLevelRow;
            if (row.Label != null)
                row.Label.text = unimplementedTopLevel ? control.Label + "（" + L.T("forge_unimplemented") + "）" : control.Label;

            row.Error = DdUiKit.NativeText(row.Root, "Error", new Vector2(406f, 4f), new Vector2(178f, rowH - 8f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (row.Error != null) row.Error.text = "";

            // M8-03 ui2：anim_spec / sound_key 从文本/置灰改为「点选」开资源选择器（试播试听回填）。
            // 动作循环单：anim_spec 行内富显示「动作名 + 循环段摘要」；含引导且有动作的字段行右侧挂「循环段」展开/收起钮
            // （无引导只保留动作名点选，Error 槽位维持「未知动作」提示）。
            if (control.Field == "anim_spec" || control.Field == "sound_key")
            {
                var workDef = s_workbench != null ? s_workbench.EditorDefinition : null;
                bool animLoopChanneled = control.Field == "anim_spec" && AnimLoopEditorRules.IsChanneled(workDef);
                string shown = control.Field == "anim_spec"
                    ? AnimLoopEditorRules.RowSummary(control.CurrentValue, animLoopChanneled)
                    : DisplayPickValue(control.Field, control.CurrentValue);
                if (string.IsNullOrEmpty(shown)) shown = "点选动作";
                row.Button = ForgeTab(row.Root, "Btn", shown,
                    new Vector2(158f, 2f), new Vector2(242f, rowH - 4f), 11, out row.ButtonLabel);
                if (control.Field == "anim_spec") s_pickAnimBtn = row.Button;
                else s_pickSoundBtn = row.Button;
                if (row.Button != null)
                {
                    row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                    ControlRow captured = row;
                    row.Button.onClick.AddListener(delegate { OpenPickerFor(captured); });
                }
                if (control.Field == "anim_spec")
                {
                    s_animLoopRowLabel = row.ButtonLabel;
                    var spec = SkillActionParser.Parse(control.CurrentValue);
                    string tok = PresentationResourceCatalog.FirstUnknownCastTrigger(control.CurrentValue);
                    bool hasAction = !string.IsNullOrEmpty(spec.Trigger1);
                    if (tok != null)
                    {
                        SetRowError(row, "未知动作：" + tok); // 动作不合法：不挂时间轴（与既有 lint 提示同源）
                    }
                    else if (animLoopChanneled && hasAction)
                    {
                        // 动作循环单：Error 槽位换成「循环段」展开/收起钮；收起且有兜底提示时 label 追加「!」提醒
                        s_animLoopToggleBtn = ForgeTab(row.Root, "AnimLoopToggle", "",
                            new Vector2(406f, 2f), new Vector2(178f, rowH - 4f), 10, out s_animLoopToggleLabel);
                        if (s_animLoopToggleBtn != null)
                        {
                            s_animLoopToggleBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                            s_animLoopToggleBtn.onClick.AddListener(OnAnimLoopToggle);
                            RefreshAnimLoopToggleLabel(workDef);
                        }
                        if (s_animLoopExpanded) BuildAnimLoopArea(content, workDef);
                    }
                    else
                    {
                        s_animLoopToggleBtn = null;
                        s_animLoopToggleLabel = null;
                    }
                }
                s_controlRows.Add(row);
                return;
            }

            switch (control.ControlKind)
            {
                case SkillDefControlKind.Toggle:
                    row.Button = ForgeTab(row.Root, "Btn", DisplayValue(control, control.CurrentValue),
                        new Vector2(158f, 2f), new Vector2(242f, rowH - 4f), 11, out row.ButtonLabel);
                    if (row.Button != null)
                    {
                        row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                        row.Button.onClick.AddListener(delegate { OnControlCycle(row); });
                    }
                    break;
                case SkillDefControlKind.Select:
                    bool emptyOptions = control.Options.Count == 0;
                    row.Button = ForgeTab(row.Root, "Btn",
                        emptyOptions ? "待资源浏览器" : DisplayValue(control, control.CurrentValue),
                        new Vector2(158f, 2f), new Vector2(242f, rowH - 4f), 11, out row.ButtonLabel);
                    if (row.Button != null)
                    {
                        row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                        if (emptyOptions)
                        {
                            row.Button.interactable = false; // icon/sound_key 暂无清单，待 03 资源浏览器
                        }
                        else if (unimplementedTopLevel)
                        {
                            // v3.2 第 5 步：运行时未接的顶层下拉置灰（改了也不生效，防玩家以为可用）
                            row.Button.interactable = false;
                        }
                        else
                        {
                            // N20：指示符走独立小 label（值文本不拼 V）
                            DdUiKit.AttachDropdownCaret(row.Button);
                            row.Button.onClick.AddListener(delegate { OpenSelectDropdown(row); });
                        }
                    }
                    break;
                case SkillDefControlKind.Slider:
                case SkillDefControlKind.Number:
                case SkillDefControlKind.Color:
                case SkillDefControlKind.Text:
                    row.Input = BuildControlInput(row.Root, "Input", control);
                    if (row.Input != null) row.Input.onEndEdit.AddListener(delegate { OnControlCommit(row, row.Input.text); });
                    break;
                case SkillDefControlKind.Group:
                default:
                    // v3.2 第 5 步：Group 灰钮占位文案按清单表面（本地化，清单单源 SkillForgeEditing）。
                    // 表面→文案键判定已下沉 Core 纯函数 GroupPlaceholderTextKey（本处只调它，禁 UI 层二级三元另判；
                    // 真值表直测见 tests/EditorControlsTests.PlaceholderTextKey_TruthTable）。
                    // GroupPlaceholder（运行时未接）→「未实装」；GroupPlaceholderEditorPending（运行时已消费、仅缺编辑器）
                    // →「已生效·编辑器待建」（禁写「未实装」，否则把可用功能谎报成没做）；其余保持「专用编辑器」。
                    var groupSurface = SkillForgeEditing.SkillForgeUnimplemented.SurfaceOf(control.Field);
                    string groupPlaceholderKey = SkillForgeEditing.SkillForgeUnimplemented.GroupPlaceholderTextKey(groupSurface);
                    string groupPlaceholderText = groupPlaceholderKey.Length == 0 ? "专用编辑器" : L.T(groupPlaceholderKey);
                    var phBtn = ForgeTab(row.Root, "Ph", groupPlaceholderText,
                        new Vector2(158f, 2f), new Vector2(242f, rowH - 4f), 11, out TMP_Text _);
                    if (phBtn != null) { phBtn.interactable = false; phBtn.navigation = new Navigation { mode = Navigation.Mode.None }; }
                    break;
            }
            // 批 C P3c：字段级诚实提示行改挂**共享控件行**（原先只挂在被撤掉的顶层平铺循环里 ⇒ 撤顶层后
            // 六条提示会一条都渲染不出来）。文案单源仍是 SkillForgeFieldWarnings.TextOf（未登记字段返回 null ⇒ 不渲染）。
            BuildFieldWarningRow(content, control.Field);
            ApplyRequiredRowHint(row); // 批 C P4：常驻武魂行 + 身份组 name/school 的「缺：X」（红码同源 lint）
            s_controlRows.Add(row);
        }

        private static InputField BuildControlInput(RectTransform parent, string name, SkillForgeControl control)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(158f, -2f);
            root.sizeDelta = new Vector2(242f, 22f);

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.UiReskin.SearchBg, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);   // B32：输入框底 searchBg（tokens §3）
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;
            DdUiKit.NewHollowImage(root, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.InputBd, 4f, 1f, false);

            var text = DdUiKit.NewText(root, "Text", new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero,
                12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            StretchChild(text, 6f, 2f, 6f, 2f);
            if (text != null) { text.supportRichText = false; text.text = control.CurrentValue ?? ""; }

            var ph = DdUiKit.NewText(root, "Placeholder", new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero,
                12, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            StretchChild(ph, 6f, 2f, 6f, 2f);
            if (ph != null) { ph.supportRichText = false; ph.text = PlaceholderFor(control); }

            var field = root.gameObject.AddComponent<InputField>();
            field.textComponent = text;
            field.placeholder = ph; // P0 单：placeholder 先于 text 绑定（旧序 text 在前，空值占位提示与真值重叠）
            field.text = control.CurrentValue ?? ""; // 22 单：真回填——经 InputField.text setter 写入，避免 AddComponent OnEnable 顺序覆盖
            field.image = bg;
            field.characterLimit = 40;
            field.lineType = InputField.LineType.SingleLine;
            // P0 单：显式兜底占位提示随值显隐——赋值顺序 + OnEnable 时序致 ph.enabled 未更新，不依赖 setter 内部语义
            if (ph != null) ph.enabled = string.IsNullOrEmpty(control.CurrentValue);
            return field;
        }

        private static string PlaceholderFor(SkillForgeControl control)
        {
            if (control == null) return "";
            if (control.ControlKind == SkillDefControlKind.Number || control.ControlKind == SkillDefControlKind.Slider)
                return string.IsNullOrEmpty(control.RangeHint) ? "数值" : control.RangeHint;
            if (control.ControlKind == SkillDefControlKind.Color) return "#RRGGBB";
            return "";
        }

        private static void OnControlCycle(ControlRow row)
        {
            if (row == null || row.Control == null || s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            string current = SkillForgeFieldAccess.GetValue(def, row.Field);
            string next;
            if (row.Control.ControlKind == SkillDefControlKind.Toggle)
                next = string.Equals(current, "true", StringComparison.OrdinalIgnoreCase) ? "false" : "true";
            else
                next = NextOption(row.Control.Options, current);
            if (next == null) return;
            if (SkillForgeFieldAccess.SetValue(def, row.Field, next))
            {
                EchoRow(row, SkillForgeFieldAccess.GetValue(def, row.Field));
                AfterEdit(def, row.Field);
                RebuildLint();
                RebuildCardFlow();
            }
        }

        private static void OpenSelectDropdown(ControlRow row)
        {
            if (row == null || row.Control == null || s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            string current = SkillForgeFieldAccess.GetValue(def, row.Field);
            // 2026-12-23：触发几率改五档下拉后，老数据非档位值（如 0.3）按「最近档」高亮选中项
            //（只影响下拉选中态：不开档不改写存量值，选档位才写回精确档位值）。选项表单源 = PassiveChanceTiers。
            if (string.Equals(row.Control.Field, "chance", StringComparison.Ordinal))
                current = PassiveChanceTiers.NearestWireOfText(current);
            OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), row.ButtonLabel, row.Control.Options, current,
                wire => SkillForgeFieldLabels.EnumValue(row.Control.Field, wire),
                wire => OnControlWireSelected(row, wire),
                row.Control.Field);
        }

        private static void OnControlWireSelected(ControlRow row, string wire)
        {
            if (row == null || s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            if (SkillForgeFieldAccess.SetValue(def, row.Field, wire))
            {
                EchoRow(row, wire);
                AfterEdit(def, row.Field);
                RebuildLint();
                RebuildCardFlow();
                // D3 真修：切换主枚举后按新值重建参数字典（清旧键+种子新键），再刷新参数面板
                if (SkillForgeEditing.IsStageMainEnumField(row.Field))
                {
                    var kind = row.Field == "targeting" ? SkillForgeCardKind.Targeting : SkillForgeCardKind.Delivery;
                    SkillForgeEditing.RebuildParamDictFor(def, kind, wire);
                    RebuildParamPanel();
                    // D-45（2026-12-14）：落种后补刷新——积分行/描述必须按**落种后的**参数字典算，
                    // 否则切枚举当次积分按「缺键」估算（cone 缺 range 显示 10.4，下一次编辑才自纠）。
                    SkillForgeDescription.RefreshIfAuto(def);
                    RefreshDescAndBudget();
                    RebuildLint();
                }
            }
        }

        private static void OnControlCommit(ControlRow row, string rawValue)
        {
            if (row == null || s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            string value = rawValue == null ? "" : rawValue.Trim();
            // G13：数值/滑条输入按 RangeSpec min/max 约束，非法不静默——回弹 + 行内红字提示
            string rangeError;
            if (row.Control != null && !SkillForgeFieldControls.TryValidateNumeric(row.Control, value, out rangeError))
            {
                EchoRow(row, SkillForgeFieldAccess.GetValue(def, row.Field));
                SetRowError(row, rangeError);
                return;
            }
            if (!SkillForgeFieldAccess.SetValue(def, row.Field, value))
            {
                EchoRow(row, SkillForgeFieldAccess.GetValue(def, row.Field));
                SetRowError(row, "非法值，已恢复");
                return;
            }
            SetRowError(row, "");
            EchoRow(row, SkillForgeFieldAccess.GetValue(def, row.Field));
            if (SkillCostPressureRules.IsOneShotMetaField(ForgeFieldMetaTable.LayerCommon, row.Field))
                s_sessionOneShotAuthorEdited = true; // 紧跟小批③：作者手改过一次性代价 ⇒ 不再自动清零
            AfterEdit(def, row.Field);
            RebuildLint();
            RebuildCardFlow();
            ApplyRequiredRowHint(row); // R-s2 s2b：提交后当拍刷新行级「缺：X」（有则写无则清，不重建面板保焦点）
            // 基础卡文案批（§3 / §8.1）：fixed_ring 改动会改「预设魂环年限 ↔ 必得环」联动提示 + 必得位魂环下限行的显隐
            // ⇒ 这两个字段依赖它，必须整区重渲（其余字段仍保焦点不重建）。
            if (string.Equals(row.Field, "fixed_ring", StringComparison.Ordinal)) RebuildParamPanel();
        }

        private static void SetRowError(ControlRow row, string message)
        {
            if (row == null || row.Error == null) return;
            row.Error.text = message ?? "";
        }

        private static ControlRow NewRow(RectTransform content, string name)
        {
            var row = new ControlRow();
            const float rowH = 26f;
            row.Root = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            row.Root.sizeDelta = new Vector2(0f, rowH);
            var le = row.Root.gameObject.AddComponent<LayoutElement>();
            le.minHeight = rowH;
            le.preferredHeight = rowH;
            return row;
        }

        private static InputField BuildRawInput(RectTransform parent, string name, float x, float width, string current)
        {
            return BuildRawInput(parent, name, x, width, current, null);
        }

        /// <summary>同前，额外给输入框一个占位提示（空值显示，如「值」「代价」；与 BuildControlInput 的 Placeholder 同口径）。</summary>
        private static InputField BuildRawInput(RectTransform parent, string name, float x, float width, string current, string placeholder)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(x, -2f);
            root.sizeDelta = new Vector2(width, 22f);
            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.NativePalette.CardGlassFill, DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);   // r28：玻璃输入框
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;
            var text = DdUiKit.NewText(root, "Text", new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero,
                12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
            StretchChild(text, 6f, 2f, 6f, 2f);
            if (text != null) { text.supportRichText = false; text.text = current ?? ""; }
            // P0 单：占位提示先于 InputField.text 建立并绑定（旧序占位提示在 text 之后创建，空值提示与真值重叠）
            Text ph = null;
            if (!string.IsNullOrEmpty(placeholder))
            {
                ph = DdUiKit.NewText(root, "Placeholder", new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero,
                    12, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap, VerticalWrapMode.Overflow, false);
                StretchChild(ph, 6f, 2f, 6f, 2f);
                if (ph != null) { ph.supportRichText = false; ph.text = placeholder; }
            }
            var field = root.gameObject.AddComponent<InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.text = current ?? ""; // 22 单：真回填——经 InputField.text setter 写入
            field.image = bg;
            field.characterLimit = 40;
            field.lineType = InputField.LineType.SingleLine;
            // P0 单：显式兜底占位提示随值显隐（赋值顺序 + OnEnable 时序致 ph.enabled 未更新）
            if (ph != null) ph.enabled = string.IsNullOrEmpty(current);
            return field;
        }

        // ============================================================================================
        // 26b 控件：枚举真下拉框浮层（单一共享实例；点击展开选项列表 → 点选收起显示中文）
        // ============================================================================================

        private static GameObject s_dropdownCanvasGo;
        private static RectTransform s_dropdownOverlay;
        private static RectTransform s_dropdownList;
        private static RectTransform s_dropdownContent;
        private static RectTransform s_dropdownScrollBox;
        // fix 批 2 · D-04：下拉触发器同一性（同触发器再点 ⇒ 收起；异触发器 ⇒ 换列表）。
        // 只存面板内部交互态引用，CloseDropdown 置 null，非探针载体（R5-1 基线已同 commit 登记）。
        private static RectTransform s_dropdownTrigger;
        private static TMP_Text s_dropdownTriggerLabel;
        private static Action<string> s_dropdownOnSelect;
        private static Func<string, string> s_dropdownToLabel;

        // 26b：下拉指示符字形/空占位单源已下沉 SkillForgeDropdownText（N20：值文本不拼指示符，
        // 指示符由 DdUiKit.AttachDropdownCaret 挂独立小 label 右对齐呈现）。

        private static void EnsureDropdownOverlay()
        {
            if (s_dropdownOverlay != null) return;

            // 独立 Canvas：sortingOrder 高于预览卡（gui+80）专用最高带（gui+90），下拉浮层不被预览卡/资源选择器遮挡。
            s_dropdownCanvasGo = new GameObject("DouluoDalu_ForgeDropdown");
            UnityEngine.Object.DontDestroyOnLoad(s_dropdownCanvasGo);
            var dcanvas = s_dropdownCanvasGo.AddComponent<Canvas>();
            dcanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            dcanvas.sortingOrder = PhantomChoiceSorting.Fallback + PhantomChoiceSorting.PreviewBandDelta + PhantomChoiceSorting.ModalDelta;
            var dscaler = s_dropdownCanvasGo.AddComponent<CanvasScaler>();
            dscaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            dscaler.referenceResolution = new Vector2(1920f, 1080f);
            dscaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            dscaler.matchWidthOrHeight = 0.5f;
            s_dropdownCanvasGo.AddComponent<GraphicRaycaster>();

            // D3 真修：建完立即按当前 InventoryGui 抬升（RaiseSortingAboveInventory 在 Open 时先于浮层懒建，
            // 若只在那里抬升，浮层首次创建时 sortingOrder 仍是写死 600，invGui≥551 时被面板/预览卡压住）。
            RaiseDropdownCanvasSorting();

            s_dropdownOverlay = DdUiKit.NewRect(s_dropdownCanvasGo.transform, "EnumDropdownOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_dropdownOverlay.offsetMin = Vector2.zero;
            s_dropdownOverlay.offsetMax = Vector2.zero;

            // 点击外部收起：全屏透明 raycast 面（不遮面板内容）
            var backdrop = DdUiKit.NewImage(s_dropdownOverlay, "Backdrop", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                new Color(0f, 0f, 0f, 0f), null, Image.Type.Simple, true);
            backdrop.rectTransform.anchorMin = Vector2.zero;
            backdrop.rectTransform.anchorMax = Vector2.one;
            backdrop.rectTransform.offsetMin = Vector2.zero;
            backdrop.rectTransform.offsetMax = Vector2.zero;
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            s_dropdownBackdropBtn = backdropBtn;
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(CloseDropdown);

            // 列表面板（中心锚，含背景 + 滚动框）
            s_dropdownList = DdUiKit.NewRect(s_dropdownOverlay, "List", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            s_dropdownList.sizeDelta = new Vector2(244f, 200f);
            // fix 批 1 · D-01（分支 B「透字」）：下拉列表底是 ScrollWoodFill（alpha 0.22 极轻半透）、且下拉画布
            // 恒在面板之上（invGui+90 > +50）⇒ 面板里的机制说明/lint 文字会透过列表底可见（读起来像被列表压住）。
            // 治法 = 在 List 下垫一层**不透明**背衬（CardFill #171A1D），必须先于 Bg 创建（同级更早 ⇒ 渲染在更底层）。
            var listBacking = DdUiKit.NewImage(s_dropdownList, "Backing", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.NativePalette.CardFill, DdUiKit.RoundSprite(4f), Image.Type.Sliced, false);
            listBacking.rectTransform.anchorMin = Vector2.zero;
            listBacking.rectTransform.anchorMax = Vector2.one;
            listBacking.rectTransform.offsetMin = Vector2.zero;
            listBacking.rectTransform.offsetMax = Vector2.zero;
            var listBg = DdUiKit.NewImage(s_dropdownList, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.NativePalette.ScrollWoodFill, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);   // r28：标准列表底
            listBg.rectTransform.anchorMin = Vector2.zero;
            listBg.rectTransform.anchorMax = Vector2.one;
            listBg.rectTransform.offsetMin = Vector2.zero;
            listBg.rectTransform.offsetMax = Vector2.zero;
            var scroll = DdUiKit.NativeScrollBox(s_dropdownList, "Scroll", new Vector2(2f, 2f), new Vector2(240f, 196f), 2f, 2f, 2f, out s_dropdownContent, DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);   // r38：独立面板列表底
            s_dropdownScrollBox = (RectTransform)scroll.transform;

            s_dropdownOverlay.gameObject.SetActive(false);
        }

        private static void CloseDropdown()
        {
            s_dropdownCloseCalls++;                        // D-19 诊断计数（零判定消费，dd_dropdowndiag 读后清零）
            s_dropdownLastCloseFrame = Time.frameCount;    // D-19 诊断时序戳（末次关闭帧号）
            s_dropdownCloseSeq = ++s_dropdownEventSeq;     // D-19 诊断亚帧调用序（同帧内 Close/Open 的先后唯一判据）
            if (s_dropdownOverlay != null) s_dropdownOverlay.gameObject.SetActive(false);
            s_dropdownTriggerLabel = null;
            s_dropdownOnSelect = null;
            s_dropdownToLabel = null;
            s_dropdownTrigger = null;
        }

        /// <summary>Esc 预处理器：下拉浮层展开时优先收浮层（返回 true 已消费），否则返回 false 交回栈顶仲裁。</summary>
        // 成长路线 B4（spec §6.1）：Esc 预处理器公开化 + 尾链成长路线浮层（全局单槽：工坊下拉优先，其次成长路线选技/年份弹窗）
        public static bool ConsumeDropdownEscape()
        {
            if (s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf)
            {
                CloseDropdown();
                return true;
            }
            return GrowthRoutePanel.ConsumeEscPreHandler();
        }

        private static void OpenEnumDropdown(RectTransform trigger, TMP_Text triggerLabel, IReadOnlyList<string> options, string current, Func<string, string> toLabel, Action<string> onSelect, string zeroExampleField = null)
        {
            s_dropdownOpenCalls++;                         // D-19 诊断计数（零判定消费，dd_dropdowndiag 读后清零）
            s_dropdownLastOpenFrame = Time.frameCount;     // D-19 诊断时序戳（末次展开调用帧号）
            s_dropdownOpenSeq = ++s_dropdownEventSeq;      // D-19 诊断亚帧调用序（同帧内 Close/Open 的先后唯一判据）
            // fix 批 2 · D-04：单点 toggle —— 同一触发器再点 ⇒ 收起（幂等确定化）；
            // 异触发器不在此拦（继续往下重建列表 = 换列表）。9 处调用点一律无需改。
            if (s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf && s_dropdownTrigger == trigger)
            {
                CloseDropdown();
                return;
            }

            s_dropdownOptionBtns.Clear(); // dd_uiprobe 波 2：下拉项族容器与本次展开同批复位（空清单也复位）
            if (options == null || options.Count == 0) return;
            EnsureDropdownOverlay();
            RaiseDropdownCanvasSorting(); // D3：每次展开前同步 InventoryGui（防面板 reopen 后 invGui 漂移）

            s_dropdownTriggerLabel = triggerLabel;
            s_dropdownOnSelect = onSelect;
            s_dropdownToLabel = toLabel;
            s_dropdownTrigger = trigger; // D-04：记录本次展开的触发器（同一性判据）

            // 清空旧选项
            for (int i = s_dropdownContent.childCount - 1; i >= 0; i--)
            {
                var child = s_dropdownContent.GetChild(i);
                if (child != null) UnityEngine.Object.Destroy(child.gameObject);
            }

            for (int i = 0; i < options.Count; i++)
            {
                string wire = options[i];
                bool isCurrent = string.Equals(wire, current, StringComparison.Ordinal);
                // 片 4b：零范例后缀只加在**展开列表**的显示文本上（s_dropdownToLabel 保持纯净 ⇒
                // 闭框值经 SkillForgeDropdownText.ClosedBoxValue(toLabel(wire)) 回流时不会带后缀）。
                BuildDropdownOption(s_dropdownContent, "Opt" + i, wire,
                    SkillForgeZeroExampleRules.OptionLabel(toLabel(wire), zeroExampleField, wire), isCurrent);
            }

            float listH = SkillForgeDropdownMetrics.ListHeight(options.Count);
            s_dropdownList.sizeDelta = new Vector2(244f, listH);
            if (s_dropdownScrollBox != null) s_dropdownScrollBox.sizeDelta = new Vector2(240f, listH - 4f);

            // 定位：触发器底部中心下方；底部超面板底时向上翻转（避免下拉出画）
            Vector3 bottomCenter = trigger.TransformPoint(new Vector3(trigger.rect.width * 0.5f, -trigger.rect.height, 0f));
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(null, bottomCenter);
            Vector2 local;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(s_dropdownOverlay, screen, null, out local);

            float halfH = s_dropdownOverlay.rect.height * 0.5f;
            float triggerH = trigger.rect.height;
            float belowCenterY = local.y - triggerH * 0.5f - listH * 0.5f - 4f;
            float belowBottom = belowCenterY - listH * 0.5f;
            float centerY;
            if (belowBottom < -halfH + 8f)
            {
                // 向上翻转：列表顶对齐触发器顶上方
                centerY = local.y + triggerH * 0.5f + listH * 0.5f + 4f;
            }
            else
            {
                centerY = belowCenterY;
            }
            // X 边界铂制（列表宽度 244，勿出屏）
            float halfW = s_dropdownOverlay.rect.width * 0.5f;
            float centerX = Mathf.Clamp(local.x, -halfW + 124f, halfW - 124f);
            s_dropdownList.anchoredPosition = new Vector2(centerX, centerY);

            s_dropdownOverlay.gameObject.SetActive(true);
        }

        private static void BuildDropdownOption(RectTransform content, string name, string wire, string label, bool isCurrent)
        {
            const float rowH = 24f;
            var row = DdUiKit.NewRect(content, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            row.sizeDelta = new Vector2(0f, rowH);
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.minHeight = rowH;
            le.preferredHeight = rowH;

            var bg = DdUiKit.NewImage(row, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                isCurrent ? DdUiKit.UiReskin.SelRow : DdUiKit.UiReskin.RowWarm, DdUiKit.RoundSprite(6f), Image.Type.Sliced, true);   // B32：选中 selRow / 普通 rowWarm（tokens §3）
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            var txt = DdUiKit.NativeText(row, "Label", new Vector2(6f, 4f), new Vector2(232f, rowH - 8f),
                11, isCurrent ? DdUiKit.NativePalette.TabGlassActiveText : DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            if (txt != null) txt.text = label;

            var btn = row.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            string capturedWire = wire;
            btn.onClick.AddListener(delegate { OnDropdownOptionPicked(capturedWire); });
            s_dropdownOptionBtns.Add(btn); // dd_uiprobe 波 2 族载体（forge.dropdown.option{i}；0 基 = 当前展开项序）
        }

        private static void OnDropdownOptionPicked(string wire)
        {
            string label = s_dropdownToLabel != null ? s_dropdownToLabel(wire) : wire;
            if (s_dropdownTriggerLabel != null) s_dropdownTriggerLabel.text = SkillForgeDropdownText.ClosedBoxValue(label);
            // N20：仅改值 label；指示符是另一枚常驻小 label，不参与回显
            var cb = s_dropdownOnSelect;
            CloseDropdown();
            if (cb != null) cb(wire);
        }

        // ============================================================================================
        // 效果块展开编辑器（payload 卡点击展开；SetPayloadKind/SetPayloadParam 核心接线）
        // ============================================================================================

        private static void AddEditorRowLabel(ControlRow row, string text)
        {
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = text;
        }

        /// <summary>
        /// 片 4b：字段级诚实提示行（六条警告的通用挂载点）。文案单源在 Core
        /// <see cref="SkillForgeFieldWarnings.TextOf"/>；返回 null 的字段一律不渲染。
        /// 专用编辑器（channel / passive_effects / weapon_filter 第二入口）在自己的编辑器里调本方法。
        /// </summary>
        private static void BuildFieldWarningRow(RectTransform content, string field)
        {
            string text = SkillForgeFieldWarnings.TextOf(field);
            // 基础卡文案批（2026-12-21 · FINAL-copy-spec §2）：六条诚实警告未登记的字段，第二来源查
            // SkillForgeFieldHints.ControlTextOf（身份组/演出组逐字段大白话说明）。两表都不命中 ⇒ 不渲染。
            if (string.IsNullOrEmpty(text)) text = SkillForgeFieldHints.ControlTextOf(field);
            if (!string.IsNullOrEmpty(text)) BuildHintRow(content, "Warn_" + field, text);
        }

        /// <summary>
        /// 年份牵制 / 精调上限 / 积分兑现的全局预览（片 3 建，积分片 c·C4 改造）。
        /// <para>数值全部来自 Core 纯函数（面板进不了测试进程）；全部用现成 <see cref="BuildHintRow"/>（纯文本行）
        /// ⇒ 不新增控件种。</para>
        /// <para>🔴 c 批两处搬家：①<b>9 环实际值全表已摘</b>，改挂效果块「倍率」行的
        /// <see cref="SkillForgeYearPreviewRules.BuildRingScaleSummary"/>（1/5/9 三点轻量摘要）——
        /// 主旋钮隐藏后年份预览必须跟着玩家真正会改的那个倍率走；②本方法由 dmg_scale 行后改到
        /// 参数控件循环之后**常驻**（否则主旋钮一隐藏，精调上限/积分预览跟着消失）。</para>
        /// </summary>
        private static void BuildYearPreviewRows(RectTransform content, SkillDefV3 def)
        {
            // 精调上限：取不到玩家魂力上限时给占位文案（绝不写 0 —— 0 会被读成「投不了」）。
            bool spiritKnown = SoulState.Local != null;
            float spiritMax = spiritKnown ? SoulState.Local.SpiritMax : 0f;
            BuildHintRow(content, "TuneCapHeadline", SkillForgeYearPreviewRules.BuildTuneHeadline(spiritKnown, spiritMax));
            AddRingPreviewRows(content, "TuneCapRing", SkillForgeYearPreviewRules.BuildTuneCapSegments(spiritKnown, spiritMax));

            // 积分片 c（M6 接真值）：积分兑现第三行——环系数 × 积分倍率（加成项）逐环兑现预览。
            // 只在加成项**启用**（kind ≠ 未选 且 分配量 > 0）时显示：未启用时倍率 =1，本行与上方 9 环摘要完全重复。
            // 数字全由 Core 单源产出（SkillBoostRules.Multiplier × ArchetypeRules.RingYearCoefficient），面板只拼串。
            bool boostOn = SkillBoostRules.IsActive(def);
            string chargeLine = SkillForgeYearPreviewRules.BuildChargePreview(boostOn, SkillBoostRules.MultiplierOf(def));
            if (!string.IsNullOrEmpty(chargeLine))
            {
                BuildHintRow(content, "ChargePreviewLine", chargeLine);
            }
            BuildHintRow(content, "ChargePreviewContract", SkillForgeYearPreviewRules.ChargePreviewContract);
        }

        // ============================================================================================
        // 批 C P3a（2026-12-11 面板单档化）：基础卡渲染器 + 身份/演出折叠组
        // ============================================================================================

        /// <summary>
        /// 基础卡渲染器（撤三档后它就是默认视图）：
        /// <list type="number">
        /// <item>common 层参数行（LayerCommon meta 12 键；根层区段接管的四键在这里被去重跳过）；</item>
        /// <item><b>根层区段</b>（魂技位/设计年份/加成项 + 派生文案）——A1 修的核心：区段从「选中卡片就 return 的
        /// 旧位置」搬进本卡，四键才真的可编辑；</item>
        /// <item>身份折叠组 + 演出折叠组（A2：撤顶层后 30+ 根层键的家）。</item>
        /// </list>
        /// 归属单源 = <see cref="SkillForgeFieldHomes"/>（面板不另写一份名单）。
        /// </summary>
        private static void BuildCommonCardEditor(RectTransform content, SkillDefV3 def)
        {
            if (content == null || def == null) return;
            BuildHintRow(content, "CommonCardHead", SkillForgeFieldHomes.CommonCardHeader());
            // 批 C P4（必填禁保存）：name/school 缺项的长句提示挂本卡首行（行内「缺：X」在身份组里，
            // 组收起时看不到 ⇒ 这里兜一句，保证「红点在卡上、点在卡上第一行就知道缺什么」）。
            BuildRequiredHintRow(content, SkillForgeCardKind.Common, -1);
            BuildMetaLayerEditor(content, def, ForgeFieldMetaTable.LayerCommon);
            BuildCommonDmgScaleRow(content, def);
            BuildRootYearBoostSection(content, def);
            BuildCollapsibleFieldGroup(content, "IdentityGroup", "身份信息",
                SkillForgeFieldHomes.Identity, def, s_identityGroupOpen, OnToggleIdentityGroup);
            BuildCollapsibleFieldGroup(content, "PresentationGroup", "演出 / 表现",
                SkillForgeFieldHomes.Presentation, def, s_presentationGroupOpen, OnTogglePresentationGroup);
            // 批 C P3c：撤顶层后，原先挂在「无卡视图」尾部的两块常驻内容（精调上限 / 积分兑现预览 +
            // 动作循环时间轴布局刷新）改挂基础卡尾部——年份/积分是根层参数的语言，基础卡就是根层视图；
            // anim_spec 行也在本卡的演出组里（时间轴柄位依赖布局后的 Track 宽 ⇒ 必须重建后刷一次）。
            BuildParamPanelTail(content, def);
        }

        /// <summary>
        /// 参数面板**尾部常驻块**（批 C P3c 从「无卡视图」搬来）：精调上限 / 9 环摘要 / 积分兑现预览，
        /// 外加动作循环时间轴的布局后刷柄。
        /// <para>挂在基础卡末尾而不是每个卡片 case 后：这些数字都是「这条技能在玩家身上能兑现多少」的
        /// 根层语言（策划改槽位/年份/加成项时看的就是它），属于基础卡的语义；其余卡是局部参数，不重复占屏。</para>
        /// </summary>
        private static void BuildParamPanelTail(RectTransform content, SkillDefV3 def)
        {
            BuildYearPreviewRows(content, def);
            if (s_animLoopArea != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(content);
                RefreshAnimLoopHandles();
            }
        }

        /// <summary>身份组展开/收起（纯 UI 态；重建面板以新态重渲）。</summary>
        private static void OnToggleIdentityGroup()
        {
            s_identityGroupOpen = !s_identityGroupOpen;
            RebuildParamPanel();
        }

        /// <summary>演出组展开/收起。</summary>
        private static void OnTogglePresentationGroup()
        {
            s_presentationGroupOpen = !s_presentationGroupOpen;
            RebuildParamPanel();
        }

        /// <summary>
        /// 折叠组：一行组头（>/v + 标题 + 键入数）+ 展开后逐键一行控件。
        /// <para>控件仍走 <see cref="BuildControlRow"/>（04 元数据 → 控件种、读写走 SkillForgeFieldAccess 单源），
        /// 本方法只排布与折叠；**不新增控件种、不新增探针锚**。</para>
        /// <para>只读键（<c>author</c>/<c>skill_id</c>）：author 已在上方常驻只读行渲过（不重复），
        /// skill_id 是身份只读键（改它等于换身份，属防撞基线形态的机械键）。</para>
        /// </summary>
        private static void BuildCollapsibleFieldGroup(RectTransform content, string rowName, string title,
            IReadOnlyList<string> fields, SkillDefV3 def, bool open, Action toggle)
        {
            if (content == null || fields == null) return;
            var head = NewRow(content, rowName + "Header");
            head.Label = DdUiKit.NativeText(head.Root, "Label", new Vector2(4f, 4f), new Vector2(560f, 18f),
                11, DdUiKit.NativePalette.Accent, TextAnchor.MiddleLeft, false);
            if (head.Label != null)
            {
                // 基础卡文案批（§5.3）：组头项数改「实渲行数」——旧值取名单长度 fields.Count，主动技身份组写
                //「18 项」而实际只渲 15 行（跳过 author/owner_id、隐 scope_tag、§8.1 隐 min_year）。
                int shownFields = CountRenderedGroupFields(fields, def);
                head.Label.text = (open ? "v " : "> ") + title + "（" + shownFields.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 项）";
            }
            head.Button = ForgeTab(head.Root, "Btn", open ? "收起" : "展开",
                new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out head.ButtonLabel);
            if (head.Button != null)
            {
                head.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                head.Button.onClick.AddListener(delegate { toggle(); });
            }
            s_controlRows.Add(head);
            if (!open) return;

            for (int i = 0; i < fields.Count; i++)
            {
                string field = fields[i];
                // 类型过滤（主动/被动各有专属键；与收集层同源，禁第二份名单）
                if (!SkillForgeFieldLayering.IsVisibleForKind(field, def.Kind)) continue;
                // author：上方已有常驻只读行（P1），组内不重复渲
                if (string.Equals(field, "author", StringComparison.Ordinal)) continue;
                // D26：owner_id 由服务器落库时写入/保留（面板无入口，不给可编辑输入框）
                if (string.Equals(field, "owner_id", StringComparison.Ordinal)) continue;
                // 基础卡文案批（§8.1 尘拍 A）：必得位魂环下限（min_year）只在设了「指定第几环必得」（fixed_ring ≥ 1）
                // 时才显示；字段本体与 lint 黄码 min_year_requires_fixed 一字不动（防 JSON/分享码写进去）。
                if (IsHiddenMinYearRow(field, def)) continue;
                SkillDefFieldMeta meta;
                if (!SkillDefFieldMetaTable.TryGet(field, out meta)) continue;
                if (string.Equals(field, "skill_id", StringComparison.Ordinal))
                {
                    string idNow = SkillForgeFieldAccess.GetValue(def, "skill_id");
                    var idRow = NewRow(content, rowName + "_skill_id");
                    idRow.Field = "skill_id";
                    idRow.Label = DdUiKit.NativeText(idRow.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                        11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
                    if (idRow.Label != null) idRow.Label.text = "技能 id（只读）";
                    var idText = DdUiKit.NativeText(idRow.Root, "Value", new Vector2(158f, 4f), new Vector2(242f, 18f),
                        11, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
                    if (idText != null)
                    {
                        // 基础卡文案批（§5.4）：空白新建技（skill_id 为空且无来源标记）不再说「内置定义」——那对玩家
                        // 自己的空白技能是错的；指路「复制为自定义」（与 lint 红「点击复制」同款出路）。
                        idText.text = string.IsNullOrEmpty(idNow)
                            ? (SkillIsEmptyBlankDraft(def) ? "（还没生成 id：先点「复制为自定义」）" : "（内置定义无自定义 id）")
                            : idNow;
                    }
                    s_controlRows.Add(idRow);
                    continue;
                }
                string current = SkillForgeFieldAccess.GetValue(def, field);
                if (string.IsNullOrEmpty(current)) current = meta.Default ?? "";
                BuildControlRow(content, rowName + "_" + field, SkillForgeFieldControls.BuildControl(meta, current));
                // 基础卡文案批（§3 末段）：指定第几环必得行下方的镜像提示（没设必得环 ⇒ Core 回 null 不渲染；
                // 与必得环不一致 ⇒ warn=true 走黄字警示行）
                if (string.Equals(field, "fixed_ring", StringComparison.Ordinal))
                {
                    bool mirrorWarn;
                    string mirror = SkillForgeDesignYearRules.FixedRingMirrorHint(
                        SkillForgeDesignYearRules.ClampSlot(def.Slot), def.FixedRing, out mirrorWarn);
                    if (!string.IsNullOrEmpty(mirror))
                    {
                        if (mirrorWarn) BuildWarnHintRow(content, rowName + "_fixed_ring_mirror", mirror);
                        else BuildHintRow(content, rowName + "_fixed_ring_mirror", mirror);
                    }
                    // 成长路线 B4（spec §5.1 口径 4）：fixed_ring 行下追加路线冲突黄字提醒（逐字由 Core GrowthRouteForgeRules 产出）
                    AppendGrowthRouteFixedRingHint(content, rowName + "_fixed_ring", def);
                }
            }
        }

        /// <summary>
        /// 基础卡文案批（§8.1）：必得位魂环下限行是否隐藏——只在「指定第几环必得」= 0（没设）时隐藏。
        /// 组头计数与渲染循环必须共用本判据（禁两处各写一份）。
        /// </summary>
        private static bool IsHiddenMinYearRow(string field, SkillDefV3 def)
        {
            return string.Equals(field, "min_year", StringComparison.Ordinal)
                   && (def == null || def.FixedRing < 1);
        }

        /// <summary>
        /// 基础卡文案批（§5.3）：折叠组头「（N 项）」的真实口径——按渲染循环**同一套过滤**数实渲行数
        /// （type 过滤 / 跳过 author / 跳过 owner_id / §8.1 隐 min_year / meta 缺失跳过）。
        /// </summary>
        private static int CountRenderedGroupFields(IReadOnlyList<string> fields, SkillDefV3 def)
        {
            if (fields == null) return 0;
            int count = 0;
            for (int i = 0; i < fields.Count; i++)
            {
                string field = fields[i];
                if (!SkillForgeFieldLayering.IsVisibleForKind(field, def.Kind)) continue;
                if (string.Equals(field, "author", StringComparison.Ordinal)) continue;
                if (string.Equals(field, "owner_id", StringComparison.Ordinal)) continue;
                if (IsHiddenMinYearRow(field, def)) continue;
                SkillDefFieldMeta meta;
                if (!SkillDefFieldMetaTable.TryGet(field, out meta)) continue;
                count++;
            }
            return count;
        }

        /// <summary>
        /// 基础卡文案批（§5.4）：「空白新建技」判据——没有自定义 id 且没有可辨识的来源标记（未从内置复制）。
        /// 只用于技能 id 只读行的文案分流，不参与任何写侧/保存判据。
        /// </summary>
        private static bool SkillIsEmptyBlankDraft(SkillDefV3 def)
        {
            if (def == null) return false;
            if (!string.IsNullOrEmpty(def.SkillId)) return false;
            return string.IsNullOrEmpty(def.TemplateRef);
        }

        /// <summary>
        /// 批 C P3a（尘拍④/B13）：<c>dmg_scale</c> 三态在本卡（基础卡）的宿主：
        /// 空/≈1 ⇒ 不渲（<see cref="SkillForgeFieldLayering.IsHiddenAtCurrentValue"/>）；
        /// ≈0 ⇒ 只读墓碑行；其它 ⇒ 正常输入框 + 实时上限红字 + 存量提示。
        /// </summary>
        private static void BuildCommonDmgScaleRow(RectTransform content, SkillDefV3 def)
        {
            const string field = "dmg_scale";
            string current = SkillForgeFieldAccess.GetValue(def, field);
            if (SkillForgeFieldLayering.IsHiddenAtCurrentValue(field, current)) return;
            if (SkillForgeFieldLayering.IsReadOnlyAtCurrentValue(field, current))
            {
                BuildDmgScaleRetiredRow(content);
                return;
            }
            SkillDefFieldMeta meta;
            if (!SkillDefFieldMetaTable.TryGet(field, out meta)) return;
            BuildControlRow(content, "CtrlRowDmgScale", SkillForgeFieldControls.BuildControl(meta, current));
            // 批 C P5（百科全书 §4.4 建议 5）：两处倍率互指。本行只管根层遗留总倍率，与效果块「满档伤害倍率」
            // 是两个 wire，改一个不会同步另一个；文案单源 SkillForgeFieldCrossRef.RootDmgScale（测试双向互指锁）。
            BuildHintRow(content, "DmgScaleCrossRef", SkillForgeFieldCrossRef.RootDmgScale);
            BuildLimitHintRow(content, "DmgScaleLimitHint",
                LimitProbe(delegate (SkillDefV3 d) { return d.DmgScale; }, SkillForgeLimitRules.FieldDmgScale));
            string legacyNote = SkillForgeYearPreviewRules.BuildLegacyDmgScaleNote(def != null ? def.DmgScale : 1f);
            if (!string.IsNullOrEmpty(legacyNote))
            {
                BuildHintRow(content, "DmgScaleLegacyNote", legacyNote);
            }
        }

        /// <summary>
        /// dmg_scale = 0 的**只读**墓碑行（316 条 v4 技能）：根层倍率已停用，伤害在效果块内。
        /// 不给输入框 = 不给「一拉就把几百条技能伤害归零」的机会；值本身一字不动（写侧完全不参与）。
        /// </summary>
        private static void BuildDmgScaleRetiredRow(RectTransform content)
        {
            var row = NewRow(content, "DmgScaleRetiredRow");
            row.Field = "dmg_scale";
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = "根层倍率";
            var note = DdUiKit.NativeText(row.Root, "Value", new Vector2(158f, 4f), new Vector2(242f, 18f),
                11, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (note != null) note.text = "已停用（伤害在效果块内）";
            s_controlRows.Add(row);
        }

        /// <summary>
        /// 积分片 c（2026-12-10）· A3/A4 收口：根层「魂技位 / 设计年份 / 加成项」区段。
        /// <para>为何只在不选卡时渲染：参数区选中任意卡片时走卡片专属字段（提前 return），
        /// 而魂技位/设计年份/加成项属于**根层公共参数**（common），语义上就是「未选具体阶段」时的视图。</para>
        /// <para>字段本体全走 <see cref="BuildMetaFieldRow"/>（LayerCommon meta 渲染器）——面板首次引用 common 层：
        /// 下拉/数值控件、粗值校验、写盘全走 ForgePanelLayerMap.TryRead/TryWrite 单源，面板不另写一份。</para>
        /// <para>A4：boost_kind 6 选 1 下拉 + boost_points 分配量 + boost_total 派生「自动」行（Hidden 不渲染，
        /// 这里手渲一行文本文案）+ 积分倍率=1+分配×费率 + R2 乙 超限专款专用黄字。</para>
        /// </summary>
        private static void BuildRootYearBoostSection(RectTransform content, SkillDefV3 def)
        {
            if (content == null || def == null) return;
            const string C = ForgeFieldMetaTable.LayerCommon;
            // 基础卡文案批（2026-12-21 · FINAL-copy-spec §5.2）：被动技隐藏根层三键（超限年份 / 额外强化项 / 投入积分数）
            // ——引擎侧被动明确忽略这三键（SkillForgeIntegralRules:762/773/811），摆出来就是「填了也白填」的诱饵。
            // 魂技位与两上限仍保留（被动也占魂技位）。字段本体与 lint 一字不动（旧数据/分享码仍可携带）。
            bool yearBoost = def.Kind == SkillDefKind.Active;

            BuildHintRow(content, "RootSectionHead", yearBoost
                ? "根层参数：预设魂环年限 / 超限年份 / 额外强化项（预设魂环年限决定借哪一档的魂环上限；额外强化项 = 6 选 1，积分倍率 = 1 + 投入积分数 × 费率）"
                : "根层参数：预设魂环年限（被动技能不计积分，不显示超限年份 / 额外强化项 / 投入积分数）");

            // ---- 魂技位（R8：**不新增键**，复用既有顶层 slot；下拉文案带该位上限年份）----
            int slot = SkillForgeDesignYearRules.ClampSlot(def.Slot);
            var slotRow = NewRow(content, "RootSlotRow");
            slotRow.Field = C + "/slot";
            slotRow.Label = DdUiKit.NativeText(slotRow.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (slotRow.Label != null) slotRow.Label.text = "预设魂环年限";
            slotRow.Button = ForgeTab(slotRow.Root, "Btn", SkillForgeDesignYearRules.SlotOptionLabel(slot),
                new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out slotRow.ButtonLabel);
            if (slotRow.Button != null)
            {
                slotRow.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                DdUiKit.AttachDropdownCaret(slotRow.Button);
                var slotBtn = slotRow.Button;
                slotBtn.onClick.AddListener(delegate
                {
                    var options = new List<string>(SkillForgeDesignYearRules.SlotCount);
                    for (int i = 1; i <= SkillForgeDesignYearRules.SlotCount; i++)
                    {
                        options.Add(i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }
                    var label = slotBtn.GetComponentInChildren<TMP_Text>();
                    OpenEnumDropdown(slotBtn.GetComponent<RectTransform>(), label, options,
                        slot.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        wire =>
                        {
                            int parsed;
                            return int.TryParse(wire, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out parsed)
                                ? SkillForgeDesignYearRules.SlotOptionLabel(parsed) : wire;
                        },
                        wire =>
                        {
                            int parsed;
                            if (!int.TryParse(wire, System.Globalization.NumberStyles.Integer,
                                System.Globalization.CultureInfo.InvariantCulture, out parsed)) return;
                            def.Slot = SkillForgeDesignYearRules.ClampSlot(parsed);
                            AfterEdit(def, null);
                            RebuildLint();
                            RebuildParamPanel(); // 上限/额度/牵制提示全跟着魂技位变
                        });
                });
                s_metaRowBtns.Add(slotRow.Button); // dd_uiprobe 族（forge.metarow）
            }
            s_controlRows.Add(slotRow);
            // 基础卡文案批（§2）：预设魂环年限的逐字段提示（slot 行是手写控件、不走 meta/共享控件路径 ⇒ 这里手挂）
            BuildHintRow(content, "RootSlotHint", SkillForgeFieldHints.Slot);
            // 基础卡文案批（§3）：档位(slot) ↔ 必得环(fixed_ring) 联动提示（5 种情况；差 ≥2 档走黄字警示行）
            bool slotLinkWarn;
            string slotLink = SkillForgeDesignYearRules.SlotFixedRingHint(slot, def.FixedRing, out slotLinkWarn);
            if (!string.IsNullOrEmpty(slotLink))
            {
                if (slotLinkWarn) BuildWarnHintRow(content, "RootSlotFixedRingWarn", slotLink);
                else BuildHintRow(content, "RootSlotFixedRingHint", slotLink);
            }

            // ---- 两上限告知（尘明确要求）：原始上限算额外积分 / 体质二段上限才是震荡阈值 ----
            SoulState soul = SoulState.Local;
            float bonusCap = 0f;
            if (soul != null) bonusCap = soul.AbsorbCapWithBonusForSlot(slot);
            BuildHintRow(content, "RootCapsNote", SkillForgeDesignYearRules.CapsNote(slot, bonusCap));

            // ---- 超限年份 / 额外强化项 / 投入积分数（仅主动技；被动技整块不渲，见上 yearBoost）----
            if (yearBoost)
            {
                // ---- 设计年份输入（over_absorb_year；缺省 0 = 不算超限） + 额度拆分 ----
                BuildRefreshableRootMetaRow(content, def, "over_absorb_year");
                BuildHintRow(content, "RootQuotaNote",
                    SkillForgeDesignYearRules.QuotaNote(slot, def.OverAbsorbYear));

                // ---- 牵制提示（设计年份 > 玩家实际环年份 ⇒ 只能发挥 X%）----
                int actualYear = RingYearOfSlot(soul, slot);
                string restraint = SkillForgeDesignYearRules.RestraintNote(def.OverAbsorbYear, slot, actualYear);
                if (!string.IsNullOrEmpty(restraint)) BuildHintRow(content, "RootRestraintNote", restraint);

                // ---- 超限爆死提示（2026-12-22 年份额度改造）：超限年份 > 这一档上限 ⇒ 告知真拿同年环硬吸的震荡代价 ----
                // 文案与数字全部来自 Core（SkillForgeDesignYearRules.OverLimitShockNote 现调 SoulShockRules / SlotCap）；
                // 未超限 ⇒ null 不渲染（零噪声）；非致命档走黄字警示行，致命档用 WarnRed 包一层红字。
                bool shockFatal;
                string shockNote = SkillForgeDesignYearRules.OverLimitShockNote(def.OverAbsorbYear, slot, out shockFatal);
                if (!string.IsNullOrEmpty(shockNote))
                {
                    if (shockFatal)
                    {
                        BuildHintRow(content, "RootShockFatalNote",
                            "<color=" + DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed) + ">" + shockNote + "</color>");
                    }
                    else
                    {
                        BuildWarnHintRow(content, "RootShockNote", shockNote);
                    }
                }

                // ---- 加成项（6 选 1）：下拉 + 分配量 + 派生「自动」行 + 倍率 + 超限专款专用黄字 ----
                BuildRefreshableRootMetaRow(content, def, "boost_kind");
                BuildRefreshableRootMetaRow(content, def, "boost_points");
                // boost_total 是 Hidden control（面板不渲控件）⇒ 派生行按「自动」文案手渲一行文本
                BuildHintRow(content, "RootBoostTotalAuto", "强化生效量（自动）：" + SkillBoostRules.Describe(def));
                string multNote = SkillForgeDesignYearRules.BoostMultiplierNote(def.BoostKind, def.BoostPoints);
                if (!string.IsNullOrEmpty(multNote)) BuildHintRow(content, "RootBoostMultiplier", multNote);
                // 描述补全批 C（§9 小单 2）：溢出量单源 = 引擎门面 Estimate(def).BoostOverflow
                // （SkillForgeBudget.Map 已四字段转发）；面板不再用 QuotaBreakdown 自算第二套溢出算术。
                string overflow = SkillForgeDesignYearRules.BoostOverflowNote(SkillForgeBudget.Estimate(def).BoostOverflow);
                if (!string.IsNullOrEmpty(overflow)) BuildWarnHintRow(content, "RootBoostOverflow", overflow);
            }
        }

        /// <summary>
        /// 根层常用字段的 meta 行 + **提交后整区重渲**（额度拆分 / 积分倍率 / 越界黄字都是派生行，
        /// 不重渲就会停在旧值上——而这正是「派生数字骗人」的经典坑）。
        /// </summary>
        private static void BuildRefreshableRootMetaRow(RectTransform content, SkillDefV3 def, string field)
        {
            ForgeFieldMeta meta = MetaOfLayer(ForgeFieldMetaTable.LayerCommon, field);
            if (meta == null) return;
            int before = s_controlRows.Count;
            BuildMetaFieldRow(content, def, ForgeFieldMetaTable.LayerCommon, meta);
            if (s_controlRows.Count <= before) return;
            // 基础卡文案批（§2）：BuildMetaFieldRow 现在会在控件行之后追加一条提示行 ⇒ 末位行不再一定是控件行；
            // 从本次新增区间里倒着找第一个带 Input 的行挂刷新监听（找不到 = 该控件无输入框，本来就不需要）。
            for (int i = s_controlRows.Count - 1; i >= before; i--)
            {
                ControlRow row = s_controlRows[i];
                if (row != null && row.Input != null)
                {
                    row.Input.onEndEdit.AddListener(delegate { RebuildParamPanel(); });
                    break;
                }
            }
        }

        /// <summary>按 (层, 字段) 取五层 meta 行；无则 null（取不到就不渲，不猜默认值）。</summary>
        private static ForgeFieldMeta MetaOfLayer(string layer, string field)
        {
            IReadOnlyList<ForgeFieldMeta> rows = ForgeFieldMetaTable.ForLayer(layer);
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, field, StringComparison.Ordinal)) return rows[i];
            }
            return null;
        }

        /// <summary>
        /// 玩家**实际吸到的该魂技位环年份**（M6 喂值契约）：读 SoulState.Local.Rings 各槽，不用 EffectiveRingYear——
        /// 新建未装备技能没有 LearnedSkill，EffectiveRingYear 那条链根本取不到值。
        /// 取不到（未吸满/无该槽）⇒ 0（由 RestraintNote 回落槽原始上限，不误报牵制）。
        /// </summary>
        private static int RingYearOfSlot(SoulState soul, int slot)
        {
            if (soul == null || soul.Rings == null || slot < 1) return 0;
            if (slot > soul.Rings.Count) return 0;
            for (int i = 0; i < soul.Rings.Count; i++)
            {
                var record = soul.Rings[i];
                if (record != null && record.Slot == slot) return record.Year;
            }
            var fallback = soul.Rings[slot - 1];
            return fallback != null ? fallback.Year : 0;
        }

        /// <summary>9 环预览分两行渲染（1-5 / 6-9 段）：单行 9 段在 10 号字 / 400 宽下会截断。</summary>
        private static void AddRingPreviewRows(RectTransform content, string rowNamePrefix, IReadOnlyList<string> segments)
        {
            if (segments == null || segments.Count == 0) return;
            const int perRow = 5;
            for (int start = 0; start < segments.Count; start += perRow)
            {
                int end = start + perRow < segments.Count ? start + perRow : segments.Count;
                string line = segments[start];
                for (int k = start + 1; k < end; k++) line += " / " + segments[k];
                BuildHintRow(content, rowNamePrefix + (start / perRow), line);
            }
        }

        /// <summary>
        /// fix 批 1 · D-01：参数面板说明行的可用文本宽（**派生链单源，禁字面量**）：
        /// `RightW 588 − viewport 17 − layout padding 4 − label 内缩 8 = 559`（见 <see cref="SkillForgeHintRowLayout.TextWidthFor"/>）。
        /// 测量宽与 label 显示宽必须同源 —— 测宽≠显示宽正是 D-13 的病根。
        /// </summary>
        private static float HintTextWidth { get { return SkillForgeHintRowLayout.TextWidthFor(RightW); } }

        /// <summary>
        /// fix 批 1 · D-01：把说明行按**显式宽测出的真实文本高**撑开（行 LayoutElement + 行根 sizeDelta + label 盒高同步）。
        /// <para>禁用无宽重载 `GetPreferredValues(text)`：它按不换行计算，多行说明只会得到单行高 ⇒ 行高 26 装 3~4 行
        /// 文本 ⇒ 向下溢出压住下一参数行（D-01 分支 A）。</para>
        /// </summary>
        private static void ApplyHintRowHeight(ControlRow row, string text)
        {
            if (row == null || row.Root == null || row.Label == null) return;
            float width = HintTextWidth;
            float pref = row.Label.GetPreferredValues(text, width, 0f).y;
            float h = SkillForgeHintRowLayout.Height(pref);
            var le = row.Root.GetComponent<LayoutElement>();
            if (le != null)
            {
                le.minHeight = h;
                le.preferredHeight = h;
            }
            row.Root.sizeDelta = new Vector2(row.Root.sizeDelta.x, h);
            row.Label.rectTransform.sizeDelta = new Vector2(width, SkillForgeHintRowLayout.LabelHeight(h));
        }

        /// <summary>单占位说明行（无控件，仅提示文案），入 s_controlRows 统一销毁（防孤儿行累积）。</summary>
        private static void BuildHintRow(RectTransform content, string rowName, string text)
        {
            text = LocalizeForDisplay(text); // D-38：替换必须早于测高（L9），否则行高按短串算 ⇒ 新文本被裁
            var row = NewRow(content, rowName);
            // D-01：label 宽 = 测宽（同源 559），并按住文本真实高撑开行高（多行说明不再压下一行）。
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(HintTextWidth, 18f),
                10, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = text;
            ApplyHintRowHeight(row, text);
            s_controlRows.Add(row);
        }

        /// <summary>
        /// 积分片 c（2026-12-10）：**警示色说明行**（黄字）。与 BuildHintRow 同形（纯文本、无控件），
        /// 只换颜色——用于「分配量超出超限额外积分」这类「不拦保存但要说清楚」的告知（R2 乙 / I3 非硬闸口径）。
        /// </summary>
        private static void BuildWarnHintRow(RectTransform content, string rowName, string text)
        {
            text = LocalizeForDisplay(text); // D-38：同上（「缺：X」与超限黄字都走这里）
            var row = NewRow(content, rowName);
            // D-01 同款：警示说明行也可能多行（受限组合/敏感提示），一律按显式宽测高撑开。
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(HintTextWidth, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = text;
            ApplyHintRowHeight(row, text);
            s_controlRows.Add(row);
        }

        // ============================================================================================
        // 2026-12-08 实时治理上限校验行（**显示层**，不拦输入、不钳定义）
        //   尘原话：「伤害系数最大的一条是 7.36，中位数是 1.00 —— 这种填写式的就不能在输入框后面加一个
        //   失效检测吗，超限就显示红字提示」。此前上限只在两个事后位置露面：写门（点保存才被拒）与 lint 黄码
        //   （在 lint 文本区，且 max_targets/召唤数/投射物数/传送距离 连黄码都没有）。
        //   为什么是「隐藏行」而不是常驻「上限 X」：参数面板视口只有 ParamPanelViewportHeight(222)、
        //   行高 ParamPanelRowHeight(26)——每个受限字段常驻一行会把基础档旋钮挤出首屏；而数值行本身已有
        //   ParamRangeHint 占位提示。**超限才占一行** = 平时零噪声，出事时立刻看得见。
        //   判定/上限/措辞全部来自 Core SkillForgeLimitRules（传 RuntimeLimits 实例，与写门/编辑器 lint 同源）；
        //   本区只做「读当前值 → 问 Core → 显示」，绝不写回定义、绝不钳制（xUnit 源码锁）。
        // ============================================================================================

        /// <summary>
        /// 单字段探针：把「从当前定义读值」与「Core 判定」拼成一句红字（空串 = 不显示）。
        /// <paramref name="read"/> 返回 null = 该字段当前未填/非数值 ⇒ 不校验（空框不该报红）。
        /// </summary>
        private static Func<SkillDefV3, string> LimitProbe(Func<SkillDefV3, float?> read, string field)
        {
            return delegate (SkillDefV3 def)
            {
                float? value = read != null ? read(def) : null;
                if (!value.HasValue) return "";
                float limit;
                string message;
                return SkillForgeLimitRules.TryCheck(field, value.Value, SkillGovernanceRules.RuntimeLimits, out limit, out message)
                    ? message : "";
            };
        }

        /// <summary>
        /// 传送距离双档探针工厂（写门友军上限 + 运行期敌军分档，同一张 limits 表；先拦住的那一档出口径）。
        /// <paramref name="readRaw"/> = 从当前定义读该行的原始字符串值（主定义 / 真身变体各自给自己的读取器）。
        /// 敌友分档按主定义的 <see cref="SkillDefV3.Targeting"/> 判（运行期分档逐目标算，定义侧只能按选目标族估）。
        /// </summary>
        private static Func<SkillDefV3, string> TeleportDistanceProbe(Func<SkillDefV3, string> readRaw)
        {
            return delegate (SkillDefV3 def)
            {
                if (def == null || readRaw == null) return "";
                // 与写门同条件：没有 teleport_targets 载荷时不判 distance（dash 的 distance 是位移距离，不归传送上限管）
                if (!SkillForgeLimitRules.HasTeleportTargetsPayload(def)) return "";
                float value;
                if (!SkillParamSyntax.TryParseNumber(readRaw(def), out value)) return "";
                float limit;
                string message;
                return SkillForgeLimitRules.TryCheckTeleportDistance(value, def.Targeting, SkillGovernanceRules.RuntimeLimits, out limit, out message)
                    ? message : "";
            };
        }

        /// <summary>主定义 <c>delivery_params.distance</c> 的双档探针（字典行用）。</summary>
        private static Func<SkillDefV3, string> TeleportDistanceProbe(string prefix, string key)
        {
            string capturedPrefix = prefix;
            string capturedKey = key;
            return TeleportDistanceProbe(delegate (SkillDefV3 d)
            {
                return SkillForgeFieldAccess.GetValue(d, capturedPrefix + capturedKey);
            });
        }

        /// <summary>从参数字典字符串值读数值（空/非数值 ⇒ null = 不校验）。</summary>
        private static float? NumberOrNull(string raw)
        {
            float value;
            return SkillParamSyntax.TryParseNumber(raw, out value) ? (float?)value : null;
        }

        /// <summary>
        /// 挂一行实时校验行（默认折叠）。行形复用 <see cref="BuildHintRow"/> 同款（NewRow + NativeText），
        /// 不新增控件种、不新增探针锚，也不改视口/行高常量。
        /// </summary>
        private static void BuildLimitHintRow(RectTransform content, string rowName, Func<SkillDefV3, string> probe)
        {
            var row = NewRow(content, rowName);
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(400f, 18f),
                10, DdUiKit.NativePalette.WarnRed, TextAnchor.MiddleLeft, false);
            s_controlRows.Add(row);
            var slot = new LimitHintRow { Row = row, Probe = probe };
            s_limitHintRows.Add(slot);
            RefreshLimitHint(slot, s_workbench != null ? s_workbench.EditorDefinition : null);
        }

        /// <summary>重算单行：超限 ⇒ 红字「⚠ …」并显示；否则清空并折叠（布局组自动跳过未激活子物体）。</summary>
        private static void RefreshLimitHint(LimitHintRow slot, SkillDefV3 def)
        {
            if (slot == null || slot.Row == null || slot.Row.Root == null || slot.Row.Label == null) return;
            string text = "";
            if (def != null && slot.Probe != null)
            {
                string message = slot.Probe(def);
                if (!string.IsNullOrEmpty(message)) text = "⚠ " + message;
            }
            TMP_Text label = slot.Row.Label;
            if (label.text != text) label.text = text;
            bool want = text.Length > 0;
            if (slot.Row.Root.gameObject.activeSelf != want) slot.Row.Root.gameObject.SetActive(want);
        }

        /// <summary>AfterEdit 统一刷新入口（改数 ⇒ 当场重算所有可见校验行；不重建面板，不打断输入焦点）。</summary>
        private static void RefreshLimitHints(SkillDefV3 def)
        {
            for (int i = 0; i < s_limitHintRows.Count; i++) RefreshLimitHint(s_limitHintRows[i], def);
        }

        private static void BuildHandlerEditor(RectTransform content, SkillDefV3 def)
        {
            // 批 C P3c：原「按档位隐藏 + 提示去切更高档」的分支删除——单档化后 IsParamKeyVisibleInTier 恒 true
            //（三档阈值已死），留着这段死代码就是给玩家一句「去切一个不存在的档位」。特殊机制卡恒可编辑。

            SkillDefFieldMeta meta;
            SkillDefFieldMetaTable.TryGet("special_handler", out meta);
            var c = SkillForgeFieldControls.BuildControl(meta, SkillForgeFieldAccess.GetValue(def, "special_handler"));
            BuildControlRow(content, "HandlerRow", c);

            // 27 单 D5：特殊机制说明（forge 无 UGUI tooltip 组件先例，用常驻说明行替代悬停 tooltip）
            // 模块组装化批 B6 文案收口：战斗 4 值硬退役后本行改「生活/世界类机制」口径，
            // 清单从 SkillV2Enums.SpecialHandlerNames 单源派生（禁手抄 wire 名——B5b 后这里还写着三个已退役
            // 战斗钩子的旧中文名，就是抄名单抄出来的死文案，玩家会去找已经写不进来的钩子；
            // B6 锁（ModularB6HandlerUiCloseoutTests）禁止这些旧名重返本文件）。
            BuildHintRow(content, "HandlerHintRow", "可选" + SkillForgeFieldLabels.SpecialHandlerConcept() + "：" + SkillForgeFieldLabels.SpecialHandlerChoices() + "（都是生活/世界类机制，选「无」= 不启用），选中即启用对应特殊行为，可留空");
        }

        private static void BuildPhaseHookRow(RectTransform content, SkillDefV3 def, int index)
        {
            var row = NewRow(content, "PhaseHook_" + index);
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = "相位挂载 #" + (index + 1);

            var phaseBtn = ForgeTab(row.Root, "Phase", SkillForgeFieldLabels.PhaseHookPhase(SkillForgeEditing.GetPhaseHookPhase(def, index)),
                new Vector2(158f, 2f), new Vector2(80f, 22f), 10, out TMP_Text phaseLabel);
            if (phaseBtn != null)
            {
                phaseBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                DdUiKit.AttachDropdownCaret(phaseBtn); // N20：指示符独立呈现（值 label 由重载统一 NoWrap+Ellipsis）
                int idx = index;
                phaseBtn.onClick.AddListener(delegate
                {
                    string cur = SkillForgeEditing.GetPhaseHookPhase(def, idx);
                    OpenEnumDropdown(phaseBtn.GetComponent<RectTransform>(), phaseLabel, SkillDefV3Wire.PhaseHookPhases, cur,
                        wire => SkillForgeFieldLabels.PhaseHookPhase(wire),
                        wire =>
                        {
                            if (SkillForgeEditing.SetPhaseHookPhase(def, idx, wire))
                            {
                                AfterEdit(def, null);
                                RebuildLint();
                            }
                        });
                });
            }
            s_phaseBtns.Add(phaseBtn); // dd_uiprobe 波 2 族载体（forge.phase{i}）

            InputField delayInput = BuildRawInput(row.Root, "Delay", 242f, 72f, PhaseFmt(SkillForgeEditing.GetPhaseHookDelay(def, index)));
            if (delayInput != null)
            {
                int idx = index;
                delayInput.onEndEdit.AddListener(delegate
                {
                    float f;
                    if (float.TryParse((delayInput.text ?? "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)
                        && SkillForgeEditing.SetPhaseHookDelay(def, idx, f))
                    {
                        AfterEdit(def, null);
                        RebuildLint();
                    }
                    else
                    {
                        delayInput.text = PhaseFmt(SkillForgeEditing.GetPhaseHookDelay(def, idx));
                    }
                });
            }

            InputField tickInput = BuildRawInput(row.Root, "Tick", 318f, 72f, PhaseFmt(SkillForgeEditing.GetPhaseHookTick(def, index)));
            if (tickInput != null)
            {
                int idx = index;
                tickInput.onEndEdit.AddListener(delegate
                {
                    float f;
                    if (float.TryParse((tickInput.text ?? "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)
                        && SkillForgeEditing.SetPhaseHookTick(def, idx, f))
                    {
                        AfterEdit(def, null);
                        RebuildLint();
                    }
                    else
                    {
                        tickInput.text = PhaseFmt(SkillForgeEditing.GetPhaseHookTick(def, idx));
                    }
                });
            }

            var del = ForgeTab(row.Root, "Del", "×", new Vector2(394f, 2f), new Vector2(24f, 22f), 11, out TMP_Text _);
            if (del != null)
            {
                del.navigation = new Navigation { mode = Navigation.Mode.None };
                int idx = index;
                del.onClick.AddListener(delegate
                {
                    SkillForgeEditing.RemovePhaseHook(def, idx);
                    AfterEdit(def, null);
                    RebuildParamPanel();
                    RebuildLint();
                    RebuildCardFlow();
                });
            }
            s_phaseDelBtns.Add(del); // dd_uiprobe 波 2 族载体（forge.phase{i}.del）
            s_controlRows.Add(row);
        }

        private static string PhaseFmt(float v)
        {
            return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        // ============================================================================================
        // G39 施放前置门编辑器（v3.2 第 5 步：条件集增删改 + 参数编辑；运行时求值已接 EvaluateCastGate）。
        // G40 年份曲线编辑器（四组 kind/rate/cap；运行时求值已接 SkillYearScalingRules）。
        // 读写真源 = SkillForgeEditing 的 gate/year_scale 访问器；词表/解析同源（SkillDefV3Wire）。
        // ============================================================================================










        // ============================================================================================
        // 动作循环缺口修复（channel 编辑器）：引导矩阵专用编辑器（引导时长/移动策略/释放模式/打断即释放/
        // drain 曲线三行——运行时真消费，无「未实装」附注）。时长>0 即进入时间轴形态（提交后 RebuildParamPanel 重建 anim_spec 行，
        // BuildControlRow 内 AnimLoopEditorRules.IsChanneled 重判 → 循环段钮/时间轴区自然出现）。
        // ============================================================================================



        // ============================================================================================
        // G41 真身态变体编辑器（true_body_variant 顶层 Group；W1 A3，2026-12-04）
        // 运行时已消费（BuildTrueBodyVariant 合成 → 旁表注册 → 施放期换 plan；客机演出读 enabled/vfx_preset），
        // 本区补齐面板入口：开关 / 特效预设 / 变体效果块（种类+参数+增删）/ 两档参数（逐键覆盖）。
        // 读写单源 = SkillForgeEditing.SkillForgeTrueBodyVariantEditor；文案键单源 = L.T（禁 UI 层硬编码中文）。
        // 缺省口径：空 = 沿用主定义；全空且关 ⇒ 变体对象归 null（与未编辑定义逐字节等价）。
        // ============================================================================================







        // ============================================================================================
        // G44 技能槽临时替换编辑器（slot_replace 顶层 Group；W1 A4，2026-12-04）
        // 运行时已消费（SkillSystem.TryArmFromCast 在宿主技施放成功后重绑本槽；窗口秒数单源
        // SkillSlotRebindRules.DefaultDurationSeconds），本区补齐面板入口：开关 / 替换目标 / 重绑窗口 / 附注。
        // 读写单源 = SkillForgeEditing.SkillForgeSlotReplaceEditor；文案键单源 = L.T（禁 UI 层硬编码中文）。
        // 缺省口径：全默认（关 + 空目标 + 时长 0）⇒ 对象归 null，序列化仍 {}（与未编辑定义等价）。
        // ============================================================================================



        // ============================================================================================
        // G46 环境条件编辑器（environment 顶层 Group）：四下拉，各含 any 缺省档。
        // 维度/词表/标签单源 = SkillForgeEditing.SkillForgeEnvironmentDims（与 gate「environment」条件行同一套）；
        // 写回 environment 子键；四维全 any ⇒ 环境对象归空（与未编辑逐字节等价 = 恒匹配旧行为）。
        // ============================================================================================


        // ============================================================================================
        // 引导打断源矩阵编辑器（interrupt_matrix 顶层 Group）：六源 × 打断开关 / 退费比例 / 仍释放。
        // 词表单源 = SkillForgeEditing.InterruptSourceOptions（schema 元数据）；读写 = SkillForgeEditing 访问器；
        // 语义优先级不在 UI 重写：附注文案只描述运行时 SkillChannelMatrixRules.ResolveInterrupt 口径。
        // 未声明的源 = 不打断（旧行为）；关掉打断 = 置 interrupt=false（保留退费/仍释放值，行为等价未声明）。
        // ============================================================================================










        private static void EchoRow(ControlRow row, string value)
        {
            if (row == null) return;
            if (row.ButtonLabel != null) row.ButtonLabel.text = DisplayValue(row.Control, value);
            if (row.Input != null && row.Input.text != value) row.Input.text = value;
        }

        // 批 C P3b（2026-12-11，19 编辑器归位）：本区原是 empower / empty_cast / passive_link /
        // passive_effects / passive_condition 的专用编辑器与共用内嵌载荷控件。处置见尘拍三档——
        //   · empower → 触发卡 empower 行组（LayerTrigger meta 行，词表/钳制单源 ForgeFieldMetaTable）；
        //   · empty_cast / passive_link → 废弃 13 假功能（只撤 UI；机制代码 13/13 活，删除动作归退役批）；
        //   · passive_effects / passive_condition → 被动卡动态属性行（504 行被动已被动态行覆盖；
        //     passive_condition.radius/duration 属 legacy 只读保留、不开编辑面，删除归退役批）。
        // 因此本区不再有编辑器代码，只留这条口径说明（禁留空注释壳）。

        // ============================================================================================
        // C32 控制递减编辑器（control_dr 顶层 Group；W2b-8b-2）
        // 运行时已递减/免控（W2b-2：SkillControlDrRules + SkillControlDrRuntime + ExecuteApplyDebuff 钩子），本区只补面板入口。
        // 文案硬约束（设计 §5.6 / W2b-2 §0.1 裁定 + 2026-12-07 DR 阶梯改造）：ratio 是「半额档减掉的比例」，阶梯 = 全额档 → 半额档 ×(1−ratio)（n = immune_at−1）→ 免控（n ≥ immune_at）
        //   ⇒ 行标签写「递减比（0=不递减，1=半额档 0）」，**禁写 ratio^n**（乘性曲线已退役）。
        // 预览行只调 SkillControlDrRules.Apply（禁在 UI 重写公式）：面板不出现 Pow/**、也不出现 ratio^ 字样。
        // ============================================================================================

        private static void BuildControlDrEditor(RectTransform content, SkillDefV3 def)
        {
            // ---- 1) 开关（关 + 子字段全默认 ⇒ 对象归 null）----
            var onRow = NewRow(content, "DrOn");
            AddEditorRowLabel(onRow, SkillForgeFieldLabels.Field("control_dr.enabled"));
            bool on = SkillForgeEditing.SkillForgeControlDrEditor.GetEnabled(def);
            onRow.Button = ForgeTab(onRow.Root, "On", on ? L.T("forge_switch_on") : L.T("forge_switch_off"),
                new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out onRow.ButtonLabel);
            s_controlDrOnBtn = onRow.Button;
            if (onRow.Button != null)
            {
                onRow.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                onRow.Button.onClick.AddListener(delegate
                {
                    bool next = !SkillForgeEditing.SkillForgeControlDrEditor.GetEnabled(def);
                    if (!SkillForgeEditing.SkillForgeControlDrEditor.SetEnabled(def, next)) return;
                    if (onRow.ButtonLabel != null) onRow.ButtonLabel.text = next ? L.T("forge_switch_on") : L.T("forge_switch_off");
                    AfterEdit(def, null);
                    RebuildParamPanel(); // 子行灰化态 + 预览行随开关变
                    RebuildLint();
                });
            }
            s_controlRows.Add(onRow);

            // ---- 2) 递减比（0..1；完整口径句放全宽行，行标签用 schema 单源短名）----
            BuildHintRow(content, "DrRatioHead", L.T("forge_control_dr_ratio"));
            var ratioRow = NewRow(content, "DrRatio");
            ratioRow.Error = DdUiKit.NativeText(ratioRow.Root, "Error", new Vector2(406f, 4f), new Vector2(178f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (ratioRow.Error != null) ratioRow.Error.text = "";
            AddEditorRowLabel(ratioRow, SkillForgeFieldLabels.Field("control_dr.ratio"));
            ratioRow.Input = BuildRawInput(ratioRow.Root, "Val", 158f, 242f,
                PhaseFmt(SkillForgeEditing.SkillForgeControlDrEditor.GetRatio(def)));
            if (ratioRow.Input != null)
            {
                ratioRow.Input.interactable = on;
                InputField ratioInput = ratioRow.Input;
                ratioInput.onEndEdit.AddListener(delegate
                {
                    float v;
                    string err = SkillForgeEditing.SkillForgeControlDrEditor.RatioRowError(ratioInput.text, out v);
                    if (err == null && SkillForgeEditing.SkillForgeControlDrEditor.SetRatio(def, v))
                    {
                        SetRowError(ratioRow, "");
                        AfterEdit(def, null);
                        RebuildParamPanel(); // 预览行同步
                        RebuildLint();
                    }
                    else
                    {
                        ratioInput.text = PhaseFmt(SkillForgeEditing.SkillForgeControlDrEditor.GetRatio(def));
                        SetRowError(ratioRow, err ?? "非法值，已恢复");
                    }
                });
            }
            s_controlRows.Add(ratioRow);

            // ---- 3) 重置窗口（秒；0 = 计数永不重置）----
            var winRow = NewRow(content, "DrWindow");
            winRow.Error = DdUiKit.NativeText(winRow.Root, "Error", new Vector2(406f, 4f), new Vector2(178f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (winRow.Error != null) winRow.Error.text = "";
            AddEditorRowLabel(winRow, SkillForgeFieldLabels.Field("control_dr.window"));
            winRow.Input = BuildRawInput(winRow.Root, "Val", 158f, 242f,
                PhaseFmt(SkillForgeEditing.SkillForgeControlDrEditor.GetWindow(def)));
            if (winRow.Input != null)
            {
                winRow.Input.interactable = on;
                InputField winInput = winRow.Input;
                winInput.onEndEdit.AddListener(delegate
                {
                    float v;
                    string err = SkillForgeEditing.SkillForgeControlDrEditor.WindowRowError(winInput.text, out v);
                    if (err == null && SkillForgeEditing.SkillForgeControlDrEditor.SetWindow(def, v))
                    {
                        SetRowError(winRow, "");
                        AfterEdit(def, null);
                        RebuildLint();
                    }
                    else
                    {
                        winInput.text = PhaseFmt(SkillForgeEditing.SkillForgeControlDrEditor.GetWindow(def));
                        SetRowError(winRow, err ?? "非法值，已恢复");
                    }
                });
            }
            s_controlRows.Add(winRow);

            // ---- 4) 免控次数（第 N 次起完全免控；0 = 永不；完整口径句放全宽行）----
            BuildHintRow(content, "DrImmuneHead", L.T("forge_control_dr_immune_at"));
            var immuneRow = NewRow(content, "DrImmune");
            immuneRow.Error = DdUiKit.NativeText(immuneRow.Root, "Error", new Vector2(406f, 4f), new Vector2(178f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (immuneRow.Error != null) immuneRow.Error.text = "";
            AddEditorRowLabel(immuneRow, SkillForgeFieldLabels.Field("control_dr.immune_at"));
            immuneRow.Input = BuildRawInput(immuneRow.Root, "Val", 158f, 242f,
                SkillForgeEditing.SkillForgeControlDrEditor.GetImmuneAt(def).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (immuneRow.Input != null)
            {
                immuneRow.Input.interactable = on;
                InputField immuneInput = immuneRow.Input;
                immuneInput.onEndEdit.AddListener(delegate
                {
                    int v;
                    string err = SkillForgeEditing.SkillForgeControlDrEditor.ImmuneAtRowError(immuneInput.text, out v);
                    if (err == null && SkillForgeEditing.SkillForgeControlDrEditor.SetImmuneAt(def, v))
                    {
                        SetRowError(immuneRow, "");
                        AfterEdit(def, null);
                        RebuildParamPanel(); // 预览行同步
                        RebuildLint();
                    }
                    else
                    {
                        immuneInput.text = SkillForgeEditing.SkillForgeControlDrEditor.GetImmuneAt(def).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        SetRowError(immuneRow, err ?? "非法值，已恢复");
                    }
                });
            }
            s_controlRows.Add(immuneRow);

            // ---- 5) 时长预览（只调 SkillControlDrRules.Apply：第 2/3 次 = 已有 1/2 次且仍在窗口内）----
            var previewRow = NewRow(content, "DrPreview");
            previewRow.Label = DdUiKit.NativeText(previewRow.Root, "Label", new Vector2(4f, 4f), new Vector2(576f, 18f),
                10, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (previewRow.Label != null)
            {
                previewRow.Label.text = L.F("forge_control_dr_preview",
                    PhaseFmt(SkillForgeEditing.SkillForgeControlDrEditor.PreviewFactor(def, 1)),
                    PhaseFmt(SkillForgeEditing.SkillForgeControlDrEditor.PreviewFactor(def, 2)));
            }
            s_controlRows.Add(previewRow);

            // ---- 6) 口径附注（同目标窗口内重复同类控制时长递减；第 immune_at 次起完全免控；换目标/超窗口归零）----
            var noteRow = NewRow(content, "DrNote");
            noteRow.Label = DdUiKit.NativeText(noteRow.Root, "Note", new Vector2(4f, 4f), new Vector2(576f, 18f),
                10, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (noteRow.Label != null) noteRow.Label.text = L.T("forge_control_dr_note");
            s_controlRows.Add(noteRow);
        }

        // ============================================================================================
        // G21 削韧处决窗口编辑器（finisher_window 顶层 Group；C3-5，2026-12-04）
        // 运行时注入 C3-3（SkillPayloadExecutor 逐目标折入 G18 目标侧池）＋ 预算/lint C3-4 均已接通，本区补齐面板入口：
        // 开关 / 触发三态 / 残血阈值 / 处决倍率 / 预算代价 / 值域提示 / 口径附注。
        // 读写单源 = SkillForgeEditing.Get/SetFinisherWindow*（钳制与词表转调 SkillFinisherRules，禁面板算术）；
        // 文案单源 = SkillForgeFieldLabels（行标签 + trigger 显示）+ L.T（开关与附注，禁 UI 层硬编码语义）；
        // 值域提示单源 = 字段元数据 RangeSpec（lint 的 range_violation / CheckRange 消费同一张表）。
        // 预算实时显示：折入已在 SkillForgeBudget.Estimate 里（C3-4），AfterEdit → RefreshDescAndBudget 自动吃到，无需新控件。
        // ============================================================================================





        // ============================================================================================
        // G45 开关技编辑器（toggle 顶层 Group；C2-3）
        // 六字段 + off_payloads 列表（kind 行 + 每键参数行全部复用既有嵌入载荷行助手）。
        // 单源：词表转调 SkillForgeEditing.ToggleDrainResourceOptions（= 元数据 RangeSpec.Allowed 同一引用）；
        // 数值校验走 SkillForgeEditing.NumberRowError（非负/有限），钳制/退 CD/持续消耗算术全在 SkillToggleRules。
        // ============================================================================================








        // ============================================================================================
        // G27 施法队列 / 预输入编辑器（收尾片）：两行（enabled 开关 + window 秒数）+ 值域提示 + 口径附注。
        // 读写真源 = SkillForgeEditing 的 cast_queue 访问器；值域单源 = 元数据 RangeSpec（禁面板硬编码 0..2）。
        // ============================================================================================


        // ============================================================================================
        // M8-演出精校（动作循环单）：时间轴编辑区构建/刷新/拖拽/预览（只打预览克隆体，绝不回落真玩家）
        // ============================================================================================

        /// <summary>
        /// 构建时间轴编辑区（anim_spec 字段行下方，参数面板滚动内容子节点）：
        /// 0~100% 归一化时间轴 + 起点柄 a / 终点柄 b（存 seg:a,b，与 ResolveClipPlan 同口径）+ 进度预览 +
        /// 完整引导预览按钮 + 清除循环段按钮 + 兜底提示行（含引导无 seg 才显）。
        /// 归一化换算零新增：拖柄值直接就是 StartNorm/EndNorm 的 0~1 值。
        /// </summary>
        private static void BuildAnimLoopArea(RectTransform content, SkillDefV3 def)
        {
            if (content == null || def == null) return;
            var spec = SkillActionParser.Parse(def.AnimSpec);
            s_animLoopAction = spec.Trigger1;
            if (spec.Segment)
            {
                // 会话拖柄初值从 ResolveClipPlan 同口径取（=StartNorm/EndNorm，含钳制/补齐），UI 不另写换算
                var plan = SkillActionParser.ResolveClipPlan(spec, 0f);
                s_animLoopA = plan.StartNorm;
                s_animLoopB = plan.EndNorm;
            }
            else
            {
                // 未配 seg：拖柄用解析器缺省（DdActionSpec 字段初值单源，不自写字面量 0.2/0.8）
                var fresh = new DdActionSpec();
                s_animLoopA = fresh.SegStart;
                s_animLoopB = fresh.SegEnd;
            }
            s_animLoopScrubT = 0f;

            bool hint = AnimLoopEditorRules.NeedsSegmentHint(def, def.AnimSpec);
            float height = hint ? AnimLoopAreaHintH : AnimLoopAreaPlainH;

            s_animLoopArea = new AnimLoopArea();
            var area = s_animLoopArea;
            area.Root = DdUiKit.NewRect(content, "AnimLoopArea", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            area.Root.sizeDelta = new Vector2(0f, height);
            area.Layout = area.Root.gameObject.AddComponent<LayoutElement>();
            area.Layout.minHeight = height;
            area.Layout.preferredHeight = height;

            var bg = DdUiKit.NewImage(area.Root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.NativePalette.CardGlassFill, DdUiKit.RoundSprite(3f), Image.Type.Sliced, false);   // r28：玻璃卡
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            // 0~100% 时间轴（拖任意位置=进度预览对应帧）
            area.Track = DdUiKit.NewRect(area.Root, "Track", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
            area.Track.sizeDelta = new Vector2(-24f, 20f);
            area.Track.anchoredPosition = new Vector2(0f, -8f);
            var trackImg = area.Track.gameObject.AddComponent<Image>();
            trackImg.color = DdUiKit.K(DdUiKit.NativePalette.PlateTop);
            trackImg.sprite = DdUiKit.RoundSprite(4f);
            trackImg.type = Image.Type.Sliced;
            trackImg.raycastTarget = true;
            area.Scrub = area.Track.gameObject.AddComponent<AnimLoopDrag>();
            area.Scrub.Role = AnimLoopDrag.DragRole.Scrub;
            area.Scrub.Track = area.Track;
            area.Scrub.OnBegin = delegate { OnAnimLoopDragBegin(AnimLoopDrag.DragRole.Scrub); };
            area.Scrub.OnMove = delegate (float t) { OnAnimLoopDragMove(AnimLoopDrag.DragRole.Scrub, t); };
            area.Scrub.OnCommit = delegate { OnAnimLoopDragEnd(AnimLoopDrag.DragRole.Scrub); };

            // [a,b] 高亮带（柄间可视区间）
            area.SegBand = DdUiKit.NewImage(area.Track, "SegBand", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                Vector2.zero, new Vector2(0f, 10f), DdUiKit.NativePalette.FrameHi,
                DdUiKit.RoundSprite(2f), Image.Type.Sliced, false);
            if (area.SegBand != null)
            {
                var c = DdUiKit.NativePalette.FrameHi;
                area.SegBand.color = new Color(c.r, c.g, c.b, 0.35f);
            }

            // 两个可拖动柄（后于 Track 挂接，射线优先命中柄）
            area.HandleA = BuildAnimLoopHandle(area.Track, "HandleA", DdUiKit.NativePalette.Accent, AnimLoopDrag.DragRole.HandleA, out area.DragA);
            area.HandleB = BuildAnimLoopHandle(area.Track, "HandleB", DdUiKit.NativePalette.FrameHi, AnimLoopDrag.DragRole.HandleB, out area.DragB);

            area.InfoLabel = DdUiKit.NativeText(area.Root, "Info", new Vector2(14f, 34f), new Vector2(300f, 16f),
                11, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            area.ProgressLabel = DdUiKit.NativeText(area.Root, "Progress", new Vector2(320f, 34f), new Vector2(238f, 16f),
                11, DdUiKit.NativePalette.Num, TextAnchor.MiddleRight, false);

            area.HintLabel = DdUiKit.NativeText(area.Root, "Hint", new Vector2(14f, 56f), new Vector2(546f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (area.HintLabel != null) area.HintLabel.text = L.T("forge_animloop_hint");

            area.FullPreviewBtn = ForgeTab(area.Root, "FullPreview", L.T("forge_animloop_full_preview"),
                new Vector2(14f, height - 30f), new Vector2(150f, 24f), 11, out TMP_Text _);
            if (area.FullPreviewBtn != null)
            {
                area.FullPreviewBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                area.FullPreviewBtn.onClick.AddListener(OnAnimLoopFullPreview);
            }
            area.ClearSegBtn = ForgeTab(area.Root, "ClearSeg", L.T("forge_animloop_clear_seg"),
                new Vector2(170f, height - 30f), new Vector2(110f, 24f), 11, out TMP_Text _);
            if (area.ClearSegBtn != null)
            {
                area.ClearSegBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                area.ClearSegBtn.onClick.AddListener(OnAnimLoopClearSeg);
            }

            RefreshAnimLoopArea(def);
        }

        private static RectTransform BuildAnimLoopHandle(RectTransform track, string name, Color color, AnimLoopDrag.DragRole role, out AnimLoopDrag drag)
        {
            var handle = DdUiKit.NewRect(track, name, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f));
            handle.sizeDelta = new Vector2(10f, 26f);
            var img = handle.gameObject.AddComponent<Image>();
            img.color = DdUiKit.K(color);
            img.sprite = DdUiKit.RoundSprite(3f);
            img.type = Image.Type.Sliced;
            img.raycastTarget = true;
            drag = handle.gameObject.AddComponent<AnimLoopDrag>();
            drag.Role = role;
            drag.Track = track;
            drag.OnBegin = delegate { SkillForgePanel.OnAnimLoopDragBegin(role); };
            drag.OnMove = delegate (float t) { SkillForgePanel.OnAnimLoopDragMove(role, t); };
            drag.OnCommit = delegate { SkillForgePanel.OnAnimLoopDragEnd(role); };
            return handle;
        }

        /// <summary>统一刷新时间轴区：提示行显隐/按钮态/柄位/文案（构建与 seg 变更后共用）。</summary>
        private static void RefreshAnimLoopArea(SkillDefV3 def)
        {
            if (s_animLoopArea == null) return;
            var area = s_animLoopArea;
            string specText = def != null ? def.AnimSpec : "";
            bool hint = AnimLoopEditorRules.NeedsSegmentHint(def, specText);
            bool hasSeg = SkillActionParser.Parse(specText).Segment;
            bool routable = s_previewRig != null && s_previewRig.IsRoutableAnim;
            var plan = SkillActionParser.ResolveClipPlan(SkillActionParser.Parse(specText), 0f);
            bool canFullPreview = AnimLoopEditorRules.FullPreviewEnabled(routable, plan);

            if (area.HintLabel != null) area.HintLabel.gameObject.SetActive(hint);
            if (area.FullPreviewBtn != null) area.FullPreviewBtn.interactable = canFullPreview;
            if (area.ClearSegBtn != null) area.ClearSegBtn.interactable = hasSeg;
            RefreshAnimLoopHandles();
            UpdateAnimLoopInfo();
            UpdateAnimLoopProgress(s_animLoopScrubT);
            RefreshAnimLoopToggleLabel(def);
        }

        /// <summary>seg 变更后刷新：提示行显隐随高度增减（按钮贴底联动），不整面板重建（拖柄会话值保留）。</summary>
        private static void RefreshAnimLoopAreaAfterSegChange(SkillDefV3 def)
        {
            var area = s_animLoopArea;
            if (area == null) return;
            string specText = def != null ? def.AnimSpec : "";
            bool hint = AnimLoopEditorRules.NeedsSegmentHint(def, specText);
            bool hasSeg = SkillActionParser.Parse(specText).Segment;
            bool routable = s_previewRig != null && s_previewRig.IsRoutableAnim;
            var plan = SkillActionParser.ResolveClipPlan(SkillActionParser.Parse(specText), 0f);

            if (area.HintLabel != null) area.HintLabel.gameObject.SetActive(hint);
            float h = hint ? AnimLoopAreaHintH : AnimLoopAreaPlainH;
            if (area.Layout != null)
            {
                area.Layout.minHeight = h;
                area.Layout.preferredHeight = h;
            }
            if (area.Root != null) area.Root.sizeDelta = new Vector2(0f, h);
            if (area.FullPreviewBtn != null)
            {
                var rt = area.FullPreviewBtn.GetComponent<RectTransform>();
                if (rt != null) rt.anchoredPosition = new Vector2(14f, -(h - 30f));
                area.FullPreviewBtn.interactable = AnimLoopEditorRules.FullPreviewEnabled(routable, plan);
            }
            if (area.ClearSegBtn != null)
            {
                var rt = area.ClearSegBtn.GetComponent<RectTransform>();
                if (rt != null) rt.anchoredPosition = new Vector2(170f, -(h - 30f));
                area.ClearSegBtn.interactable = hasSeg;
            }
            RefreshAnimLoopHandles();
            UpdateAnimLoopInfo();
            UpdateAnimLoopProgress(s_animLoopScrubT);
            RefreshAnimLoopToggleLabel(def);
        }

        /// <summary>按会话拖柄值定位两柄与 [a,b] 高亮带（Track 宽变化后重调）。</summary>
        private static void RefreshAnimLoopHandles()
        {
            var area = s_animLoopArea;
            if (area == null || area.Track == null) return;
            float w = area.Track.rect.width;
            if (area.HandleA != null) area.HandleA.anchoredPosition = new Vector2(s_animLoopA * w, 0f);
            if (area.HandleB != null) area.HandleB.anchoredPosition = new Vector2(s_animLoopB * w, 0f);
            if (area.SegBand != null)
            {
                float bandW = (s_animLoopB - s_animLoopA) * w;
                area.SegBand.rectTransform.sizeDelta = new Vector2(bandW, 10f);
                area.SegBand.rectTransform.anchoredPosition = new Vector2(s_animLoopA * w, 0f);
            }
        }

        private static void UpdateAnimLoopInfo()
        {
            var area = s_animLoopArea;
            if (area == null || area.InfoLabel == null) return;
            area.InfoLabel.text = AnimLoopEditorRules.SegSummary(s_animLoopA, s_animLoopB);
        }

        private static void UpdateAnimLoopProgress(float t)
        {
            s_animLoopScrubT = t;
            var area = s_animLoopArea;
            if (area == null || area.ProgressLabel == null) return;
            area.ProgressLabel.text = L.F("forge_animloop_progress", AnimLoopEditorRules.PercentLabel(t));
        }

        private static void RefreshAnimLoopRowLabel(SkillDefV3 def)
        {
            if (s_animLoopRowLabel == null || def == null) return;
            string shown = AnimLoopEditorRules.RowSummary(def.AnimSpec, true);
            s_animLoopRowLabel.text = string.IsNullOrEmpty(shown) ? "点选动作" : shown;
        }

        private static void RefreshAnimLoopToggleLabel(SkillDefV3 def)
        {
            if (s_animLoopToggleLabel == null) return;
            bool hint = def != null && AnimLoopEditorRules.NeedsSegmentHint(def, def.AnimSpec);
            // 指示符用 ASCII（v/>/!），零字形风险（与 SkillForgeDropdownText.CaretGlyph 同款考量）
            s_animLoopToggleLabel.text = L.T("forge_animloop_toggle")
                + (s_animLoopExpanded ? " v" : " >") + (hint && !s_animLoopExpanded ? "!" : "");
        }

        /// <summary>克隆装配变化后刷新时间轴区预览按钮启停（克隆缺失→置灰，绝不回落真玩家）。</summary>
        private static void RefreshAnimLoopPreviewEnable()
        {
            var area = s_animLoopArea;
            if (area == null || area.FullPreviewBtn == null || s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            bool routable = s_previewRig != null && s_previewRig.IsRoutableAnim;
            var plan = SkillActionParser.ResolveClipPlan(SkillActionParser.Parse(def.AnimSpec), 0f);
            area.FullPreviewBtn.interactable = AnimLoopEditorRules.FullPreviewEnabled(routable, plan);
        }

        private static void OnAnimLoopToggle()
        {
            s_animLoopExpanded = !s_animLoopExpanded;
            // 收起=退出预览：克隆体回常态（speed 复位），防残留卡帧；展开重建时间轴区
            if (!s_animLoopExpanded && s_previewRig != null) s_previewRig.EndFreeze();
            RebuildParamPanel();
        }

        private static void OnAnimLoopClearSeg()
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            string next = SkillActionParser.WithoutSegment(def.AnimSpec);
            if (!SkillForgeFieldAccess.SetValue(def, "anim_spec", next)) return;
            // 清空=整段循环旧行为：拖柄回解析器缺省（DdActionSpec 字段初值单源），进度归零
            var fresh = new DdActionSpec();
            s_animLoopA = fresh.SegStart;
            s_animLoopB = fresh.SegEnd;
            s_animLoopScrubT = 0f;
            AfterEdit(def, "anim_spec");
            RebuildLint();
            RebuildCardFlow();
            RefreshAnimLoopAreaAfterSegChange(def);
            RefreshAnimLoopRowLabel(def);
        }

        private static void OnAnimLoopFullPreview()
        {
            if (s_workbench == null || s_previewRig == null || !s_previewRig.IsRoutableAnim) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            // 完整引导预览：起手 0→a 一次 → 循环 [a,b] 2~3 轮 → 结束自然回落；内部再判 IsValid/状态存在，绝不回落真玩家
            var plan = SkillActionParser.ResolveClipPlan(SkillActionParser.Parse(def.AnimSpec), 0f);
            s_previewRig.StartFullPreview(plan);
        }

        private static void OnAnimLoopDragBegin(AnimLoopDrag.DragRole role)
        {
            // 拖拽即冻结预览会话：先结束可能正在播的完整引导预览，防两套调度踩踏
            if (s_previewRig != null) s_previewRig.EndFullPreview();
        }

        private static void OnAnimLoopDragMove(AnimLoopDrag.DragRole role, float t)
        {
            if (s_animLoopArea == null) return;
            switch (role)
            {
                case AnimLoopDrag.DragRole.Scrub:
                    UpdateAnimLoopProgress(t);
                    FreezeAnimLoopAt(t);
                    break;
                case AnimLoopDrag.DragRole.HandleA:
                    s_animLoopA = AnimLoopEditorRules.ClampSegStart(t, s_animLoopB);
                    RefreshAnimLoopHandles();
                    UpdateAnimLoopInfo();
                    FreezeAnimLoopAt(s_animLoopA);
                    break;
                case AnimLoopDrag.DragRole.HandleB:
                    s_animLoopB = AnimLoopEditorRules.ClampSegEnd(s_animLoopA, t);
                    RefreshAnimLoopHandles();
                    UpdateAnimLoopInfo();
                    FreezeAnimLoopAt(s_animLoopB);
                    break;
            }
        }

        private static void OnAnimLoopDragEnd(AnimLoopDrag.DragRole role)
        {
            if (role == AnimLoopDrag.DragRole.Scrub) return; // 进度条只预览不写回
            CommitAnimLoopSegment();
        }

        /// <summary>拖柄松手提交：钳制后的 seg:a,b 写回 def（清空=整段循环旧行为），零新 DSL 零新字段。</summary>
        private static void CommitAnimLoopSegment()
        {
            if (s_workbench == null || s_animLoopArea == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            string next = AnimLoopEditorRules.SetSegment(def.AnimSpec, s_animLoopA, s_animLoopB);
            if (!SkillForgeFieldAccess.SetValue(def, "anim_spec", next)) return;
            AfterEdit(def, "anim_spec");
            RebuildLint();
            RebuildCardFlow();
            RefreshAnimLoopAreaAfterSegChange(def);
            RefreshAnimLoopRowLabel(def);
        }

        /// <summary>冻结克隆体到当前动作的 t 帧；克隆缺失/无动作静默跳过（绝不回落真玩家——试放零侵扰边界）。</summary>
        private static void FreezeAnimLoopAt(float t)
        {
            if (s_previewRig == null || !s_previewRig.IsRoutableAnim) return;
            if (string.IsNullOrEmpty(s_animLoopAction)) return;
            s_previewRig.FreezeAt(s_animLoopAction, t);
        }

        /// <summary>动作换选后刷新时间轴区（seg 保留=柄位不变；选「无」=seg 清空回缺省）与行富显示。</summary>
        private static void RefreshAnimLoopAfterActionPick(SkillDefV3 def, string newSpec)
        {
            var area = s_animLoopArea;
            if (area == null) return;
            var spec = SkillActionParser.Parse(newSpec);
            s_animLoopAction = spec.Trigger1;
            if (!spec.Segment)
            {
                var fresh = new DdActionSpec();
                s_animLoopA = fresh.SegStart;
                s_animLoopB = fresh.SegEnd;
            }
            else
            {
                var plan = SkillActionParser.ResolveClipPlan(spec, 0f);
                s_animLoopA = plan.StartNorm;
                s_animLoopB = plan.EndNorm;
            }
            s_animLoopScrubT = 0f;
            RefreshAnimLoopAreaAfterSegChange(def);
            UpdateAnimLoopProgress(s_animLoopScrubT);
        }

        private static string DisplayValue(SkillForgeControl control, string value)
        {
            if (control != null && control.ControlKind == SkillDefControlKind.Toggle)
                return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? "开" : "关";
            // N20：下拉闭框空占位全仓单源（SkillForgeDropdownText.EmptyPlaceholder），不自写法字面量
            if (string.IsNullOrEmpty(value)) return SkillForgeDropdownText.EmptyPlaceholder;
            // Fix 6：Select 枚举值中文化（目标/投送/钩子等），未知字段/资源名原样。
            if (control != null && control.ControlKind == SkillDefControlKind.Select)
                return SkillForgeFieldLabels.EnumValue(control.Field, value);
            return value;
        }

        private static string NextOption(IReadOnlyList<string> options, string current)
        {
            if (options == null || options.Count == 0) return null;
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i], current, StringComparison.Ordinal))
                    return options[(i + 1) % options.Count];
            }
            return options[0];
        }

        // M8-03 ui2：演出字段点选回显（空值给占位，带位移标注）。
        private static string DisplayPickValue(string field, string value)
        {
            if (string.IsNullOrEmpty(value)) return field == "anim_spec" ? "点选动作" : "点选音效";
            string suffix = field == "anim_spec" && PresentationResourceCatalog.HasDisplacement(value) ? "（带位移）" : "";
            return value + suffix;
        }

        // M8-03 ui2：开资源选择器，选中回填（动画写 none 表达「无」，音效同）。
        private static void OpenPickerFor(ControlRow row)
        {
            if (row == null || s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            if (row.Field == "anim_spec")
            {
                string current = SkillForgeFieldAccess.GetValue(def, row.Field);
                PresentationResourcePicker.Open(PresentationPickerKind.Anim, current, "", 1f, delegate (PresentationPickResult r)
                {
                    // 动作循环单：换动作保留 seg（选「无」整体清空为显式无动作）；写口径单源 SkillActionParser.WithAction
                    string next = SkillActionParser.WithAction(current, PresentationPicker.AnimSpecOrNone(r.Value));
                    if (SkillForgeFieldAccess.SetValue(def, row.Field, next))
                    {
                        SetRowError(row, ""); // 换选后动作必合法（白名单 token 或 none），清旧「未知动作」提示
                        if (row.ButtonLabel != null)
                        {
                            bool channeled = AnimLoopEditorRules.IsChanneled(def);
                            string shown = AnimLoopEditorRules.RowSummary(next, channeled);
                            row.ButtonLabel.text = string.IsNullOrEmpty(shown) ? "点选动作" : shown;
                        }
                        AfterEdit(def, row.Field);
                        RebuildLint();
                        RebuildCardFlow();
                        RefreshAnimLoopAfterActionPick(def, next);
                    }
                });
            }
            else if (row.Field == "sound_key")
            {
                string current = SkillForgeFieldAccess.GetValue(def, row.Field);
                PresentationResourcePicker.Open(PresentationPickerKind.Sound, current, "", 1f, delegate (PresentationPickResult r)
                {
                    if (SkillForgeFieldAccess.SetValue(def, row.Field, PresentationPicker.SoundKeyOrNone(r.Value)))
                    {
                        EchoRow(row, SkillForgeFieldAccess.GetValue(def, row.Field));
                        AfterEdit(def, row.Field);
                        RebuildLint();
                        RebuildCardFlow();
                    }
                });
            }
        }

        /// <summary>批 C P4：lint 缓存失效（无模板 / 无定义）。保存按钮与红点一律回落「无」。</summary>
        private static void ClearLintCache()
        {
            s_lintReport = null;
            s_lintReportDef = null;
            if (s_saveBtn != null) s_saveBtn.interactable = false;
        }

        /// <summary>
        /// 批 C P4：缓存的 lint 结果（只认**同一条定义**）。面板各处重建顺序不一（有的先重建卡片再算 lint），
        /// 所以红点 /「缺：X」只读缓存、绝不在渲染路径里重算 lint（那会多出第五处 LintForEdit 调用点，
        /// 破 BatchBUiSmallTests 的四调用点源码锁）；定义引用变了而还没重算 ⇒ 返回 null（宁可不打点，不串台）。
        /// </summary>
        private static SkillDefLintReport CachedLintReport(SkillDefV3 def)
        {
            if (def == null || s_lintReport == null) return null;
            return ReferenceEquals(s_lintReportDef, def) ? s_lintReport : null;
        }

        /// <summary>当前编辑定义的缓存 lint（面板内部小包装，省得每处都写 s_workbench 判空）。</summary>
        private static SkillDefLintReport CachedLintReportForEditor()
        {
            if (s_workbench == null) return null;
            return CachedLintReport(s_workbench.EditorDefinition);
        }

        /// <summary>
        /// 批 C P4：卡片级必填红点（卡片上沿中央 8px 红点）。卡片只是**入口**——点它进参数面板才看得到「缺：X」，
        /// 所以卡片上不塞长文案（128 宽的卡塞不下），文案统一在对应卡的第一行。
        /// </summary>
        private static void BuildRequiredCardDot(RectTransform root, SkillForgeCardKind kind, int payloadIndex)
        {
            if (root == null) return;
            string text = SkillForgeRequiredHints.CardHintText(CachedLintReportForEditor(), kind, payloadIndex);
            if (text.Length == 0) return;
            DdUiKit.NewImage(root, "ReqDot", new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -4f),
                new Vector2(8f, 8f), DdUiKit.NativePalette.WarnText, DdUiKit.RoundSprite(4f), Image.Type.Sliced, false);
        }

        /// <summary>
        /// 批 C P4：行级「缺：X」——写进行内**既有** Error 槽（不新增控件/锚）。无缺项时不动该槽，
        /// 行内别的错误（数值越界回弹等）照常显示；两边都要写时以 lint 红为准（红是拦保存的那一档）。
        /// </summary>
        private static void ApplyRequiredRowHint(ControlRow row)
        {
            if (row == null || row.Error == null) return;
            SkillDefLintReport report = CachedLintReportForEditor();
            // 身份行优先（审察 B-2）：name / school / wuhun_id 这类「行宿主」先按 row.Field 逐字匹配，
            // 拿不到再落字典键路径（否则身份行提示会因整体改调而丢失）。
            string text = SkillForgeRequiredHints.RowHintText(report, row.Field);
            if (text.Length == 0)
            {
                text = SkillForgeRequiredHints.RowHintTextForField(report, row.Field, row.PayloadIndex);
            }
            if (text.Length > 0)
            {
                row.Error.text = text;
                return;
            }
            // R-s2 s2b：无缺项时清掉旧「缺：」提示（行级提示随编辑当拍刷新，不再等面板重建）——
            // 只清「缺：」开头（保住数值越界等别的错误文案，沿用本方法上方注释口径）。
            if (row.Error.text != null && row.Error.text.StartsWith(SkillForgeRequiredHints.MissingPrefix, StringComparison.Ordinal))
            {
                row.Error.text = "";
            }
        }

        /// <summary>
        /// fix 批 3 · D-03（H1「缓存时效」）：**lint 缓存刷新后回头补刷已建行**的全行级「缺：X」。
        /// <para>为什么需要：<see cref="RefreshEditor"/> 的顺序是「建行（RebuildParamPanel）→ 算 lint（RebuildLint）」，
        /// 而换模板走 JSON 克隆 ⇒ 建行当拍 <see cref="CachedLintReportForEditor"/> 的引用判等必不中、返回 null ⇒
        /// <b>首建时所有行都没有提示</b>；「收起/展开一下提示才出来」正是缓存迟到一拍的可见表征。</para>
        /// <para>纪律：只读缓存、<b>绝不重算 lint</b>（重算会多出第五处 LintForEdit 调用点，且从 RebuildLint 回来的路径会自环）；
        /// 只写各行<b>既有</b> Error 槽，不重建控件、不抢焦点；行已被销毁/无 Error 槽的由 ApplyRequiredRowHint 自带 guard 跳过。</para>
        /// </summary>
        private static void RefreshRequiredRowHints()
        {
            for (int i = 0; i < s_controlRows.Count; i++)
            {
                ControlRow row = s_controlRows[i];
                ApplyRequiredRowHint(row);
            }
            // UX 批 D-21（2026-12-15）：卡级「缺：X」提示行随缓存刷新当拍同步（只读缓存、不重算 lint、不重建控件）。
            // 文本空 ⇒ 整行 SetActive(false) 不占行高；有缺项 ⇒ 显隐 + 文本 + 行高一起更新。
            for (int i = 0; i < s_requiredCardHints.Count; i++)
            {
                CardHintEntry entry = s_requiredCardHints[i];
                if (entry == null || entry.Row == null) continue;
                string t = SkillForgeRequiredHints.CardHintText(CachedLintReportForEditor(), entry.Kind, entry.PayloadIndex);
                if (entry.Row.Label != null) entry.Row.Label.text = LocalizeForDisplay(t);
                ApplyHintRowHeight(entry.Row, t);
                if (entry.Row.Root != null) entry.Row.Root.gameObject.SetActive(t.Length > 0);
            }
        }

        /// <summary>批 C P4：本卡「缺：X」提示行（与卡片红点同源；无缺项不渲染 ⇒ 一行行高都不占）。</summary>
        private static void BuildRequiredHintRow(RectTransform content, SkillForgeCardKind kind, int payloadIndex)
        {
            // UX 批 D-21（2026-12-15）：恒建行并登记（空文本时整行 SetActive(false) 不占位）——
            // 这样「补齐→提示消失 / 删空→提示出现」在缓存刷新当拍由 RefreshRequiredRowHints 同步，不再等面板重建。
            string text = SkillForgeRequiredHints.CardHintText(CachedLintReportForEditor(), kind, payloadIndex);
            string rowName = payloadIndex >= 0
                ? "ReqHint_" + kind.ToString() + payloadIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "ReqHint_" + kind.ToString();
            int before = s_controlRows.Count;
            BuildWarnHintRow(content, rowName, text);
            if (s_controlRows.Count <= before) return;
            ControlRow row = s_controlRows[s_controlRows.Count - 1];
            s_requiredCardHints.Add(new CardHintEntry { Row = row, Kind = kind, PayloadIndex = payloadIndex });
            if (text.Length == 0)
            {
                if (row.Label != null) row.Label.text = "";
                if (row.Root != null) row.Root.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// D-38 文案批：面板三出口（lint 区 / 说明行 / 警示行）统一的显示层 wire→标签替换。
        /// 单源实现 = <see cref="SkillForgeFieldLabels.LocalizeWireKeys"/>；此处只做一层薄封装，便于换实现与源锁。
        /// </summary>
        private static string LocalizeForDisplay(string text)
        {
            return SkillForgeFieldLabels.LocalizeWireKeys(text);
        }

        /// <summary>lint 滚动视口内容高（外框 72 − 上下内缩各 4 = 64；UX 批 D-24 由 40 抬高，≈4 行 @11pt）。</summary>
        private const float LintScrollViewportHeight = 64f;

        /// <summary>
        /// fix 批 1b · D-17：**lint 文本唯一写入点**（写文本 + 按显式宽测高把 LayoutElement 撑起来）。
        /// <para>为什么必须显式宽：无宽重载按「不换行」算高（D-13 同款病根）⇒ 多行 lint 会被算成一行高，
        /// 内容高不涨、滚动条不出现、超出的行被视口裁掉 = 又回到「另有 N 条看不到」。</para>
        /// <para>内容宽 = RightW 588 − viewport 17 − layout padding 4 = 567（<see cref="SkillForgeHintRowLayout.ContentWidthFor"/>，禁字面量）；
        /// ContentSizeFitter（内容）按 preferredHeight 自动长高，滚动由此可达。</para>
        /// </summary>
        private static void SetLintText(string text)
        {
            if (s_lintText == null) return;
            text = LocalizeForDisplay(text); // D-38：先替换再写文本/测高（L9）
            s_lintText.text = text ?? "";   // setter 体内**唯一**合法文本赋值（禁写成自调用 —— 同方法再调自己会无限递归 StackOverflow）
            var le = s_lintText.GetComponent<LayoutElement>();
            if (le == null) return;
            float width = SkillForgeHintRowLayout.ContentWidthFor(RightW);
            float pref = s_lintText.GetPreferredValues(s_lintText.text, width, 0f).y;
            float h = pref > LintScrollViewportHeight ? pref : LintScrollViewportHeight;
            le.minHeight = h;
            le.preferredHeight = h;
        }

        private static void RebuildLint()
        {
            // 卫生债（05单）：LintForEdit 三处（OnSaveAs/OnSaveToLibrary/RebuildLint）+ 1649 行 Divergent，抽 LintEditor() 统一。
            if (s_lintText == null) return;
            if (s_workbench == null) { SetLintText(""); ClearLintCache(); return; }
            var def = s_workbench.EditorDefinition;
            if (def == null) { SetLintText(""); ClearLintCache(); return; }

            var report = SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions());
            // 批 C P4（必填禁保存）：缓存 + 保存按钮置灰 = lint 无红（CanSave = RedCount==0，**不是恒 true**）。
            // 点击路径的红码拦截（OnSaveToLibrary / 分享导出里的 !report.CanSave ⇒ ShowSaveInterception）原样保留：
            // 置灰是「事前看得见」，拦截是「事后兜得住」——键盘/脚本/将来新入口绕过置灰时仍拦得住。
            s_lintReport = report;
            s_lintReportDef = def;
            if (s_saveBtn != null) s_saveBtn.interactable = report.CanSave;
            s_lintText.richText = true;

            // fix 批 3 · D-03（H1）：缓存三连写已就绪 ⇒ 回头补刷**已建好**的行级「缺：X」。
            // 落点必须在缓存写之后、下方「无红无黄」早退（✓ 可保存 / incomplete）之前：
            // 早退①②③ 都在缓存写之前 return（无 lint UI / 无定义），本就没有有效报告可刷；
            // 挂方法末尾则会漏掉早退④（无红无黄）这条路径。
            RefreshRequiredRowHints();

            // F11：伤害拆散合计≠100% 红码级拦保存（与 lint 红码同口径，进 lint 区红优先显示）
            string compositionBlock = ForgePanelLayerNav.CompositionSaveBlockReason(def);
            string compositionRed = compositionBlock == null
                ? ""
                : "<color=" + DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed) + ">[红] " + compositionBlock + "</color>";
            // 26c C1：卡片流完整性告警（缺目标/投送时黄提示，不硬拦截）
            string incomplete = SkillForgeModular.IsFlowComplete(s_presence)
                ? ""
                : "<color=#FFD180>[黄] " + SkillForgeModular.MissingStageHint(s_presence) + "</color>";
            // UX 批 D-37（2026-12-15 尘拍 P8=A）：被动「启用=关」时被动容器校验按设计整块跳过（SkillDefV3Lint 闸门保留）
            // ⇒ 面板并入 lint incomplete 组合给诚实提示（早退④与全量行都可见；不改 lint 码、不触 BuiltinYellow 132）。
            if (def.Kind == SkillDefKind.Passive && !def.Enabled)
            {
                string passiveOffHint = L.T("forge_passive_disabled_no_validation");
                incomplete = incomplete.Length > 0
                    ? incomplete + SkillForgeEditing.LfChar + passiveOffHint
                    : passiveOffHint;
            }

            if (report.RedCount == 0 && report.YellowCount == 0)
            {
                if (compositionRed.Length > 0) { SetLintText(compositionRed); return; }
                if (incomplete.Length > 0) { SetLintText(incomplete); return; }
                SetLintText("<color=#B8E6B8>✓ 可保存</color>");
                return;
            }
            // 红优先稳定排序（红 → 黄 → 绿），**不再按可视行数截尾**（fix 批 1b · D-17 甲案：框内滚动全量显示）。
            var ordered = new List<SkillDefLintIssue>();
            CollectSeverity(ordered, report.Issues, SkillDefLintSeverity.Red);
            CollectSeverity(ordered, report.Issues, SkillDefLintSeverity.Yellow);
            CollectSeverity(ordered, report.Issues, SkillDefLintSeverity.Green);

            // 行序 红 → 黄 → 绿 → incomplete（顺序契约不变）；**全量铺开**，超出 48px 由 lint 滚动容器承载。
            var lines = new List<string>(ordered.Count + 2);
            if (compositionRed.Length > 0) lines.Add(compositionRed);
            for (int i = 0; i < ordered.Count; i++)
            {
                lines.Add(SeverityTag(ordered[i].Severity, ordered[i].Code) + ordered[i].Message
                    + SkillForgeEditing.FormatSuggestion(ordered[i].Suggestion)); // 6 去重：避免「（建议：建议…）」
            }
            if (incomplete.Length > 0) lines.Add(incomplete);
            SetLintText(string.Join(SkillForgeEditing.LfChar.ToString(), lines));
        }

        private static void CollectSeverity(List<SkillDefLintIssue> into, List<SkillDefLintIssue> source, SkillDefLintSeverity severity)
        {
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i].Severity == severity) into.Add(source[i]);
            }
        }

        /// <summary>
        /// 三色标签（【2026-12-23 尘拍板 · 积分硬上限】原「重黄」码 budget_over 已升红，重黄专支整段抹除：
        /// 负分走 `case Red` ⇒ 「[红] 余额不足：剩余积分 X（须 ≥ 0 才能保存）」，与其余红码同形）。
        /// </summary>
        private static string SeverityTag(SkillDefLintSeverity severity, string code = null)
        {
            switch (severity)
            {
                case SkillDefLintSeverity.Red: return "<color=" + DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed) + ">[红] ";
                case SkillDefLintSeverity.Yellow: return "<color=" + DdUiKit.HexTag(DdUiKit.NativePalette.Accent) + ">[黄] ";
                default: return "<color=" + DdUiKit.HexTag(DdUiKit.NativePalette.Good) + ">[绿] ";
            }
        }

        /// <summary>Fix 4：红闸保存拦截人话提示（保存被拦截：<首条红字原因>），替代静默 RebuildLint。</summary>
        private static void ShowSaveInterception(SkillDefLintReport report)
        {
            if (s_lintText == null) return;
            string msg = SkillForgeEditing.InterceptionMessage(report);
            s_lintText.richText = true;
            string red = DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed);
            SetLintText(msg.Length == 0
                ? "<color=" + red + ">保存被拦截：存在校验错误</color>"
                : "<color=" + red + ">" + msg + "</color>");
        }

        private static void OnTrial()
        {
            // 27 隐藏闸（尘拍板 2026-11-29）：所有试放入口同一道闸——隐藏态即使被其它路径（快捷键/脚本/后续新入口）调到也一律不执行；
            // 试放真机代码保留 dormant 不删，dev 开 [魂技工坊] 显示试放按钮=true 重启即原样恢复。
            if (!TrialCastVisible) return;
            if (s_workbench == null || s_trialResult == null) return;
            // 23 单：试放防抖（0.5s 冷却），模态反复点不连发 Execute
            if (Time.realtimeSinceStartup - s_lastTrialTime < 0.5f) return;
            s_lastTrialTime = Time.realtimeSinceStartup;

            var def = s_workbench.EditorDefinition;
            if (def == null) { s_trialResult.text = "未选择模板"; return; }
            var result = SkillForgeTrial.Prepare(def);
            if (!result.Ok) { s_trialResult.text = "× " + result.Error; return; }

            // 23 单：Prepare.Summary 保留回显 + 安全区提醒施放前预告（真伤害，非仅成功后）
            string preview = SkillForgeTrial.DescribePreview(result.Summary);

            // 23 单：真机执行（同 ConsoleCommands.DdPrimitive 口径）；扣魂力/CD 在 SkillSystem 调用方，故试放天然不扣。
            var p = Player.m_localPlayer;
            if (p == null)
            {
                s_trialResult.text = preview + "\n" + SkillForgeTrial.DescribeExecute(false, 0, SkillForgeTrialExecuteFail.NoLocalPlayer);
                return;
            }
            SkillExecutionContext execCtx;
            bool ok;
            // 26a A3 + 27b A3：试放真伤害仍打靶怪，但抑制真玩家本体表现（动画/位移/特效，预览克隆已另播 cast）。
            // 27b 根因①：抑制置位须提前到任何试放动画路径（PlayTrialCastAnim 的 SharedAnimRouter 回落）之前，
            // 且全部出口（含异常）成对复位，否则回落会在抑制前打真玩家、异常路径泄漏抑制到正式施放。
            SkillChoreography.SuppressCasterAnim = true;
            try
            {
                // 22 单：预览模型同步播 cast 动作（anim_spec 首个 trigger），解决「试放被界面挡住」看不清演示
                PlayTrialCastAnim(def);
                ok = SkillPrimitiveRunner.Execute(p, SoulState.Ensure(p), result.Plan, null, out execCtx);
            }
            finally
            {
                SkillChoreography.SuppressCasterAnim = false;
            }
            // 27i：回显真实受体——不再用预选 Selection.Characters.Count（施放前候选快照，不随实际对靶伤害更新），
            // 改读 execCtx.ActualHits（ExecuteDamage 真正打到靶才去重记录）；Self 目标不计施法者自身。
            int targets = execCtx != null ? execCtx.ActualHits.Count : 0;
            var fail = ok ? SkillForgeTrialExecuteFail.None : SkillForgeTrialExecuteFail.UnsupportedDelivery;
            s_trialResult.text = preview + "\n" + SkillForgeTrial.DescribeExecute(ok, targets, fail);
        }

        /// <summary>试放前把 anim_spec 首个 cast 动作投到预览克隆（未知 trigger 静默跳过，不播真玩家）。</summary>
        private static void PlayTrialCastAnim(SkillDefV3 def)
        {
            if (def == null || string.IsNullOrEmpty(def.AnimSpec)) return;
            if (PresentationResourceCatalog.FirstUnknownCastTrigger(def.AnimSpec) != null) return;
            var spec = SkillActionParser.Parse(def.AnimSpec);
            if (spec == null || string.IsNullOrEmpty(spec.Trigger1)) return;
            SharedAnimRouter.Play(spec.Trigger1);
        }

        private static void OnAddPayload()
        {
            if (s_workbench == null) return;
            // M3/H5 拦截闸（上限 8 块 / empower 单槽）：置灰 + 提示双保险（按钮可能未重建，这里再拦一道）。
            string blocked = ForgePanelLayerNav.EffectBlockAddBlockReason(s_workbench.EditorDefinition);
            if (blocked != null)
            {
                if (s_lintText != null) SetLintText("不能再加效果块：" + blocked);
                RefreshAddPayloadGate();
                return;
            }
            if (SkillForgeEditing.AddPayload(s_workbench.EditorDefinition, SkillPayloadKind.Damage))
            {
                s_compositionRowState.Clear(); // 增删段批：块表变了 ⇒ 拆散空行记忆整体清（防下标复用串台）
                AfterEdit(s_workbench.EditorDefinition, null);
                RebuildCardFlow();
                RebuildLint();
            }
        }

        /// <summary>
        /// 「＋效果块」可用性闸（M3/H5）：禁用态 + 卡片流标题行给原因（复用现成 label，不新增控件/锚）。
        /// 判定单源 = <see cref="ForgePanelLayerNav.EffectBlockAddBlockReason"/>（上限常量引 meta:65）。
        /// </summary>
        private static void RefreshAddPayloadGate()
        {
            if (s_workbench == null) return;
            string reason = ForgePanelLayerNav.EffectBlockAddBlockReason(s_workbench.EditorDefinition);
            if (s_addPayloadBtn != null) s_addPayloadBtn.interactable = reason == null;
            if (s_flowLabel != null)
            {
                s_flowLabel.text = reason == null ? "效果块卡片流" : "效果块卡片流（＋效果块已置灰：" + reason + "）";
            }
        }

        private static void OnRemovePayload(int index)
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            // R5/D1：特殊机制块禁删（× 已隐藏，这里再兜一层）
            if (SkillForgeEditing.IsLockedPayloadBlock(def, index))
            {
                if (s_lintText != null) SetLintText("特殊机制块只读：不能删除（技能其他部分仍可编辑）");
                return;
            }
            if (SkillForgeEditing.RemovePayload(def, index))
            {
                s_compositionRowState.Clear(); // 增删段批：块下标左移 ⇒ 拆散空行记忆整体清（防下标复用串台）
                // 23 单：删除后选中下标复位（被删块之后的下标左移；被删块/删空则收起）
                if (s_selectedCard == SkillForgeCardKind.Payload)
                {
                    if (s_selectedPayloadIndex == index || def.Payloads.Count == 0)
                    {
                        s_selectedCard = SkillForgeCardKind.Common; // 删掉正选中的块 ⇒ 回到基础卡
                        s_selectedPayloadIndex = -1;
                    }
                    else if (s_selectedPayloadIndex > index)
                    {
                        s_selectedPayloadIndex -= 1;
                    }
                }
                AfterEdit(def, null);
                RebuildCardFlow();
                RebuildLint();
                RebuildParamPanel();
            }
            else if (s_lintText != null)
            {
                SetLintText("删除失败：下标越界");
            }
        }

        /// <summary>删除固定阶段卡（瞄准/投送/钩子/相位），入撤销栈可恢复（26c C1）。</summary>
        private static void OnRemoveStageCard(SkillForgeCardKind kind)
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            if (SkillForgeModular.RemoveStage(def, s_presence, kind))
            {
                if (s_selectedCard == kind)
                {
                    s_selectedCard = SkillForgeCardKind.Common; // 删掉正选中的卡 ⇒ 回到基础卡
                    s_selectedPayloadIndex = -1;
                }
                AfterEdit(def, null);
                RefreshCardsAndLint();
            }
            else if (s_lintText != null)
            {
                SetLintText("该阶段卡已不存在，无法删除");
            }
        }

        /// <summary>卡片流+参数面板+lint 统一刷新（对齐既有 Param→Lint 顺序，26c 审察收口）。</summary>
        private static void RefreshCardsAndLint()
        {
            RebuildCardFlow();
            RebuildParamPanel();
            RebuildLint();
        }

        private static void OnMovePayload(int fromIndex, int toIndex)
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            // R5：特殊机制块锁位（块序=执行序）；按钮已置灰，这里再拦一道防别的调用点绕过
            if (!SkillForgeEditing.CanMovePayload(def, fromIndex, toIndex > fromIndex ? 1 : -1))
            {
                if (s_lintText != null) SetLintText("无法移动：特殊机制块锁位（块序=执行序）或已达边界");
                return;
            }
            if (SkillForgeEditing.MovePayload(def, fromIndex, toIndex))
            {
                s_compositionRowState.Clear(); // 增删段批：块序变了 ⇒ 拆散空行记忆整体清（防下标复用串台）
                // 23 单：移动后选中下标重映射（纯函数 RemapSelectedIndex）
                s_selectedPayloadIndex = SkillForgeEditing.RemapSelectedIndex(s_selectedPayloadIndex, fromIndex, toIndex);
                AfterEdit(def, null);
                RebuildCardFlow();
                RebuildLint();
                RebuildParamPanel();
            }
            else if (s_lintText != null)
            {
                SetLintText("无法移动：已达边界或效果块不足");
            }
        }

        private static void OnSelectCard(SkillForgeCardKind kind, int payloadIndex)
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;

            if (kind == SkillForgeCardKind.Payload)
            {
                if (def.Payloads == null || payloadIndex < 0 || payloadIndex >= def.Payloads.Count)
                {
                    s_selectedCard = SkillForgeCardKind.Common; // 块不存在 ⇒ 回到基础卡
                    s_selectedPayloadIndex = -1;
                }
                else if (s_selectedCard == SkillForgeCardKind.Payload && s_selectedPayloadIndex == payloadIndex)
                {
                    s_selectedCard = SkillForgeCardKind.Common; // 再点一次收起 = 回到基础卡（P3c 撤顶层后没有「无卡」态）
                    s_selectedPayloadIndex = -1;
                }
                else
                {
                    s_selectedCard = SkillForgeCardKind.Payload;
                    s_selectedPayloadIndex = payloadIndex;
                }
            }
            else
            {
                s_selectedPayloadIndex = -1;
                // 再点一次收起 = 回到基础卡（P3c 裁决①a：收起语义改回基础卡，面板不存在「无卡 → 顶层平铺」态）
                s_selectedCard = (s_selectedCard == kind) ? SkillForgeCardKind.Common : kind;
            }
            RebuildCardFlow();   // 23 单：重建卡片流使选中高亮即时生效（原先不重建，高亮滞后）
            RebuildParamPanel();
        }

        /// <summary>卡片是否当前选中（payload 卡按下标，其余按种类）；供 BuildFlowCard 着色。</summary>
        private static bool IsCardSelected(SkillForgeCardKind kind, int payloadIndex)
        {
            if (kind == SkillForgeCardKind.Payload)
                return s_selectedCard == SkillForgeCardKind.Payload && payloadIndex == s_selectedPayloadIndex;
            return s_selectedCard == kind;
        }

        // ============================================================================================
        // 05c：撤销/重做 + 保存到库 + 自动描述 + 预算预览
        // ============================================================================================

        private static void ResetHistory()
        {
            var def = s_workbench != null ? s_workbench.EditorDefinition : null;
            if (s_history == null) s_history = new SkillForgeHistory();
            if (def == null) return;
            try
            {
                s_history.Reset(def, s_presence);
            }
            catch (ArgumentException e)
            {
                // def 含 NaN/Inf 时 SkillDefV3Json.Serialize 抛 ArgumentException（编辑器数值字段经 TryParseNumber 拒绝 NaN，实际不可达）；
                // 不可快照则禁用撤销重做，不崩面板。
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 历史快照失败：" + e.Message);
                s_history = new SkillForgeHistory();
            }
        }

        /// <summary>编辑后统一入口：手改覆盖 desc_auto=false / 改数描述跟随 / 入撤销栈（含阶段标记）/ 刷新描述与预算。</summary>
        private static void AfterEdit(SkillDefV3 def, string changedField)
        {
            if (def == null) return;
            s_presence = SkillForgeStagePresence.FromDef(def); // 26c：阶段存在始终从 def 派生（None 态=已删）
            if (changedField == "display_desc")
            {
                def.DescAuto = false; // 手改覆盖
            }
            else
            {
                SkillForgeDescription.RefreshIfAuto(def); // 改数描述跟随
            }
            if (s_history != null)
            {
                try { s_history.Record(def, s_presence); }
                catch (ArgumentException e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 撤销快照失败：" + e.Message); }
            }
            RefreshDescAndBudget();
            RefreshLimitHints(def); // 2026-12-08：实时治理上限校验行随改数同步重算（超限当场红字，不用等保存）
            TryRefreshAimPreview(); // 21 单（05d 片）：改参（半径/张角/长度/射程）即刷新瞄准形状预览
        }

        private static void OnUndo()
        {
            if (s_workbench == null || s_history == null) return;
            SkillDefV3 restored;
            if (!s_history.Undo(out restored, out _) || restored == null) return;
            s_workbench.ApplyEditorDefinition(restored);
            s_presence = SkillForgeStagePresence.FromDef(restored); // 阶段存在随 def 派生（与快照标记一致）
            RefreshEditor();
            TryRefreshAimPreview(); // 21 单（05d 片）：撤销改回定义也刷新瞄准形状预览
        }

        private static void OnRedo()
        {
            if (s_workbench == null || s_history == null) return;
            SkillDefV3 restored;
            if (!s_history.Redo(out restored, out _) || restored == null) return;
            s_workbench.ApplyEditorDefinition(restored);
            s_presence = SkillForgeStagePresence.FromDef(restored); // 阶段存在随 def 派生（与快照标记一致）
            RefreshEditor();
            TryRefreshAimPreview(); // 21 单（05d 片）：重做改回定义也刷新瞄准形状预览
        }

        private static void OnSaveToLibrary()
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null)
            {
                if (s_lintText != null) SetLintText("未选择模板，无法保存");
                return;
            }
            // 15a：创造提交授权（三级权限 + 14 治理闸钩子；拒绝回可直接展示的人话文案）
            string denyReasonText;
            if (!TryAuthorizeCreation(out denyReasonText))
            {
                if (s_lintText != null) SetLintText(denyReasonText);
                return;
            }
            var report = SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions());
            if (!report.CanSave)
            {
                ShowSaveInterception(report);
                return;
            }
            // 12b2 范围 7：写盘前再过一道「自定义库口径」（含基线形态 skill_id 判红）。
            // 为何不并进 LintForEdit：编辑器口径还含预算注入（BudgetLintOptions），本片不改 SkillForgeEditing；
            // 两处是同一个真源（SkillDefV3Lint.LintSingle），选项已收口到治理档 LintOptions。
            // P1-4 销账：CustomLibrary 硬编码 → SkillGovernanceRules.LintOptions(RuntimeLimits)——写门/入池门/编辑器
            // 三处同源（服主调高 cfg 后工坊黄线与写门一致，不再各写一份 10/30）。
            var customGate = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            if (!customGate.CanSave)
            {
                ShowSaveInterception(customGate);
                return;
            }
            // F11：伤害拆散合计≠100% 拦保存（尘批准；红字提示，与 lint 红码同口径拦）
            string compositionBlock = ForgePanelLayerNav.CompositionSaveBlockReason(def);
            if (compositionBlock != null)
            {
                if (s_lintText != null)
                {
                    s_lintText.richText = true;
                    string red = DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed);
                    SetLintText("<color=" + red + ">保存被拦截：" + compositionBlock + "</color>");
                }
                return;
            }
            // v3.2 第 5 步（第 3 步接线点兑现）：创作预校验软提示改由 lint 红预算码承担（【2026-12-23 积分硬上限】负分=红拦保存）；
            // 下面保存成功后仍附额度预判（诊断用，不拦）。
            // （允许提前设计、成长后启用；施放硬闸单源仍是 SkillSystem 里 PlayerBudgetRules 权威复判）。
            // v3.2 第 6 步：保存即投稿（设计稿 §7 链路第一环）——房主/单人走 14 写服务（治理闸+注册表+本地库
            // +消费面重载，失败带人话拒绝）；客机先落本地库（作品保留只读）再投稿 RPC，服务器治理闸重判，
            // 回执经 MessageHud 提示（投稿被拒不删本地作品，快照门禁保证联机不可施放）。
            bool isServer = false;
            try { isServer = ZNet.instance != null && ZNet.instance.IsServer(); }
            catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 服务器状态判定失败（按客机路径）：" + e.Message); }
            bool submitted = false;
            if (isServer)
            {
                string reason;
                SkillGovernanceVerdict verdict;
                if (!SkillRegistryWriteService.TryWriteDefinition(def, out reason, out verdict))
                {
                    if (s_lintText != null) SetLintText("保存被服务器治理闸拒绝：" + reason);
                    return;
                }
            }
            else
            {
                // D26：客机本地存前盖本机角色 owner（避免离线保存/投稿被拒时本地副本 owner 空 → 按老定义全服共享）；
                // 取不到角色身份 fail-closed（写空 owner 等于把作品变成全服共享）。
                string localOwnerId = SkillOwnerIdentity.LocalOwnerId();
                if (string.IsNullOrEmpty(localOwnerId))
                {
                    if (s_lintText != null) SetLintText("无法识别本机角色身份（玩家尚未就绪），请稍等再保存");
                    return;
                }
                def.OwnerId = localOwnerId;
                if (!SkillForgeLibraryStore.Save(def))
                {
                    if (s_lintText != null) SetLintText("保存失败：定义库不可写或 skill_id 为空");
                    return;
                }
                try { submitted = SkillRegistrySyncRuntime.SubmitDefinition(def); }
                catch (Exception e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 投稿发送失败：" + e.Message); }
                // forge-audit §4.7：投稿已发出 ⇒ 「我的投稿」若已展开则自动刷新一次（列表请求与投稿 RPC 同连接有序，
                // 回执会带上刚入队的新条目；严格「回执到达」钩子在 SkillRegistrySyncRuntime，本小单不跨文件，见交付说明）
                if (submitted) SkillForgeMySubmissionsView.NotifySubmitSent();
            }
            LoadSavedCustoms();
            // N-R3B-4：定义库重载会把同 skill_id 条目打回派生 Meta/交互包；定义刚落盘比模板快照新 → 保留定义，其余按磁盘真值回写
            LoadSavedTemplates(true);
            RefreshCategoryButtons();
            RebuildTemplateList();
            // 成长路线 B4（spec §5.1）：保存成功后把本机玩家路线该槽改为该技能（已获得槽/非本武魂/空槽不改）
            // B5 · m12（2026-12-23）：**权威写入不得由展示组件（s_lintText）的 null 判断决定** ⇒ 先算路线联动，再决定要不要拼 lint 文本。
            string routeNote = ApplyGrowthRouteLinkOnSave(def);
            if (s_lintText != null)
            {
                // forge-audit §4.7：完成文案按 verdict 分叉——直入池（CanCreate）现状文案；
                // 待审队列（!CanCreate && CanSubmit）改「已提交审核，等待服主审核（通过后全服同步）」。
                string doneText = isServer
                    ? "✓ 已保存到定义库并写入服务器注册表 " + def.SkillId
                    : (submitted
                        ? (s_authorizeVerdict.CanCreate
                            ? "✓ 已保存到定义库，已投稿服务器（结果稍后提示）" + def.SkillId
                            : L.T("forge_save_submit_queued"))
                        : "✓ 已保存到定义库（未连接服务器，仅本地保留）" + def.SkillId);
                SetLintText(doneText + routeNote);
            }
        }

        // ============================================================================================
        // 成长路线 B4（spec §5.1 口径 4）：fixed_ring 保存时的路线联动
        //   · 保存前：fixed_ring 行下追加黄字提醒（GrowthRouteForgeRules.Evaluate 产出文案，面板不自拼字）；
        //   · 保存后：把本机玩家当前路线该槽改为该技能（经 GrowthRouteRuntime.TrySetRouteSlot 权威/客机 op）。
        //   · 已获得槽（锁定不可改）/ 非本武魂 / 未觉醒 / 空槽 ⇒ 不改路线（Evaluate 已判）。
        // ============================================================================================

        private static string ResolveGrowthRouteSkillName(string wuhunId, string skillId)
        {
            if (string.IsNullOrEmpty(wuhunId) || string.IsNullOrEmpty(skillId)) return "";
            // B5 · m12：先读轻量定义快照（零 IO、零整库重载）；未命中（刚保存/未加载）才回落授予池视图（唯一池装配口）。
            // 旧写法无条件调 GrantPoolViewOf ⇒ CustomEntriesOf ⇒ LoadCustomDefinitions（1082 条 JSON 往返 + Merge + Build）。
            SkillDefV3 snap;
            if (SkillSystem.TryGetDefSnapshot(skillId, out snap) && snap != null)
                return snap.Name ?? "";
            List<SkillSystem.GrantPoolViewEntry> view;
            if (!SkillSystem.GrantPoolViewOf(wuhunId, out view) || view == null) return "";
            for (int i = 0; i < view.Count; i++)
            {
                if (view[i] != null && string.Equals(view[i].SkillId, skillId, StringComparison.Ordinal))
                    return view[i].Name ?? "";
            }
            return "";
        }

        private static GrowthRouteForgeDecision EvaluateGrowthRouteForgeLink(SkillDefV3 def, SoulState soul)
        {
            var empty = new GrowthRouteForgeDecision();
            if (def == null || soul == null || !soul.IsAwakened) return empty;
            if (def.FixedRing < 1 || def.FixedRing > GrowthRouteRules.SlotCount) return empty;
            if (def.FixedRing == GrowthRouteRules.TrueBodySlot) return empty;
            GrowthRouteState route = GrowthRouteRuntime.CurrentRoute(soul);
            string acqId = "";
            string acqName = "";
            List<SkillRefRecord> learned = SkillSystem.ParseSkillRefs(soul.LearnedSkills ?? "");
            for (int i = 0; i < learned.Count; i++)
            {
                if (learned[i] != null && learned[i].Slot == def.FixedRing)
                {
                    acqId = learned[i].SkillId ?? "";
                    acqName = learned[i].Name ?? "";
                    break;
                }
            }
            string wuhunId = def.WuhunId ?? "";
            return GrowthRouteForgeRules.Evaluate(def.FixedRing, wuhunId, def.SkillId, def.Name, soul.SoulId, route,
                acqId, acqName, delegate (string id) { return ResolveGrowthRouteSkillName(wuhunId, id); });
        }

        private static void AppendGrowthRouteFixedRingHint(RectTransform content, string rowName, SkillDefV3 def)
        {
            GrowthRouteForgeDecision decision = EvaluateGrowthRouteForgeLink(def, SoulState.Local);
            if (decision == null || string.IsNullOrEmpty(decision.HintZh)) return;
            if (decision.Warn) BuildWarnHintRow(content, rowName + "_growth_route", decision.HintZh);
            else BuildHintRow(content, rowName + "_growth_route", decision.HintZh);
        }

        private static string ApplyGrowthRouteLinkOnSave(SkillDefV3 def)
        {
            GrowthRouteForgeDecision decision = EvaluateGrowthRouteForgeLink(def, SoulState.Local);
            if (decision == null || !decision.ShouldSetRouteSlot) return "";
            string message;
            if (!GrowthRouteRuntime.TrySetRouteSlot(SoulState.Local, decision.Slot, decision.NewSkillId, out message))
                return "";
            string name = ResolveGrowthRouteSkillName(def.WuhunId ?? "", decision.NewSkillId);
            if (string.IsNullOrEmpty(name)) name = decision.NewSkillId;
            return "；成长路线第" + decision.Slot.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "魂技已改为「" + name + "」";
        }

        private static void OnToggleDescAuto()
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            def.DescAuto = !def.DescAuto;
            SkillForgeDescription.RefreshIfAuto(def);
            if (s_history != null)
            {
                try { s_history.Record(def, s_presence); }
                catch (ArgumentException e) { if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 撤销快照失败：" + e.Message); }
            }
            RefreshDescAndBudget();
            RebuildParamPanel();
        }

        private static void RefreshDescAndBudget()
        {
            var def = s_workbench != null ? s_workbench.EditorDefinition : null;
            if (s_descAutoBtn != null)
            {
                var label = s_descAutoBtn.GetComponentInChildren<TMP_Text>();
                if (label != null) label.text = def != null && def.DescAuto ? "描述：自动" : "描述：手改";
            }
            if (s_descPreview != null)
            {
                s_descPreview.text = def != null ? SkillForgeFieldLabels.LocalizeWireKeys(SkillForgeDescription.Resolve(def)) : ""; // D-38：只改显示副本
            }
            if (s_budgetText != null)
            {
                s_budgetText.richText = true;
                if (def == null)
                {
                    s_budgetText.text = "";
                }
                else
                {
                    var e = SkillForgeBudget.Estimate(def);
                    // r34 解冲突：语义/文案取 main（R5 起「复杂度」→「积分」口径，负分诚实标注），
                    // 只把红字 token 换成浅木底可读的 InkRed（我们的皮肤口径）。
                    // 积分片 a（R5 中间态）：玩家面从「复杂度」切成「剩余积分」（可负）。
                    // 【2026-12-23 尘拍板 · 积分硬上限】原「仅参考不影响施放」口径作废：负分 = lint 红
                    // budget_over（保存/投稿/分享码导入拦截；施放不拦）。Describe 已自带「余额不足，保存将被拦截」，
                    // 此处只补“官方技标准分统一调整中”的告知。
                    // 积分片 c · R5 收口：内置官方技的标准分还在统一批（W05_A02a 等按新费率加代价/调值），
                    // 现阶段负分多为「标准分未定」而非玩家写错 ⇒ 判决文案里诚实标注，避免玩家照负分乱调值。
                    string warn = e.OverThreshold
                        ? "<color=" + DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed) + ">（官方技标准分统一调整中）</color>"
                        : "";
                    // M8-03 ui3：追加演出侧预算（VFX/音效/动画数量），超预算红字可存非硬拦截
                    var pb = PresentationPicker.CountPresentation(def.AnimSpec, def.SoundKey, def.VfxPreset);
                    string presWarn = pb.Over ? "<color=" + DdUiKit.HexTag(DdUiKit.NativePalette.WarnRed) + ">（演出超预算，可存）</color>" : "";
                    s_budgetText.text = "积分 " + SkillForgeBudget.Describe(e) + warn + " · " + PresentationPicker.DescribeBudget(pb) + presWarn;
                }
            }
            if (s_undoBtn != null) s_undoBtn.interactable = s_history != null && s_history.CanUndo;
            if (s_redoBtn != null) s_redoBtn.interactable = s_history != null && s_history.CanRedo;
            // 26c D2：无可清（无效果块/相位/钩子/固定阶段）时清空按钮置灰
            if (s_clearBtn != null) s_clearBtn.interactable = def != null && SkillForgeModular.CanClear(def, s_presence);
        }

        // ============================================================================================
        // 15a：玩家创造权限 + 分享码导出/导入（弹窗与清空确认遮罩同范式）
        // 权限：D3 三级权限——实机符号取值（ZNet/Jotunn/cfg）全在 TryAuthorizeCreation 调用点，
        //       纯函数 ForgePermission.Evaluate 只吃四元组（单人本地语义：本机玩家=服主 → isHost=isServer）。
        // 分享码：导出=规范化 JSON→Deflate→Base64（SkillShareCode 纯核心）；导入=解码→04 lint+钳制
        //       （与「保存到库」同口径双闸）→ 填编辑器（走换模板六点刷新通路，含 TryRefreshAimPreview）。
        // C27 人话提示槽：导入成功后探 AimBoundsProbeRegistry（判定实装归 06 R2；默认宽容探针恒 Ok）。
        // ============================================================================================

        /// <summary>
        /// 15a 创造提交授权：权限纯函数（四元组实机取值）→ 14 治理闸（v3.2 第 6 步起真实实现）。
        /// 拒绝回可直接展示的人话文案（非本地化键）：权限键（verdict.ReasonKey）在本函数内经 L.T 落文案，
        /// 治理闸 gateReason 本身就是 ComposeRejectMessage 人话——调用方直接透出，不再 L.T。
        /// </summary>
        private static bool TryAuthorizeCreation(out string denyReasonText)
        {
            denyReasonText = "";
            s_authorizeVerdict = default; // forge-audit §4.4（2a 单）：verdict 三态缓存默认 fail-closed（全 false）
            try
            {
                // 实机取值（纯函数不碰运行时）：
                //   isServer = ZNet.instance.IsServer()（反编译核实：public bool IsServer() → m_isServer）；
                //   isHost   = isServer：单人本地语义=本机玩家即服主（专用服无本地玩家，面板语境不成立）；
                //   isAdmin  = Jotunn SynchronizationManager.PlayerIsAdmin（仓库既有 4 处同口径；服主机器
                //              Jotunn 初始化为 true，客机由服务器按 adminlist 核验后 RPC 下发）；
                //   allowPlayers = forge-audit §4.9 服主审查开关（SkillGovernanceConfig.HostReviewEnabled，IsAdminOnly 服主锁）。
                //     serverAllowsPlayerCreate（第 4 参语义）＝「可直入池（免审）」＝ !服主审查；未绑定/异常 ⇒ false（审查开启）。
                bool isServer = ZNet.instance != null && ZNet.instance.IsServer();
                bool isHost = isServer;
                var sm = Jotunn.Managers.SynchronizationManager.Instance;
                bool isAdmin = sm != null && sm.PlayerIsAdmin;
                bool allowPlayers = !SkillGovernanceConfig.HostReviewEnabled();
                // 片 5c（H10/M2）：黑名单拦截点 = **源 skill_id**（复制出的 dd_custom_ 新 id 不拦，
                // 故必须用编辑区当前定义的源 id 判——复制/另存/保存三处闸共用本函数即同源）。
                string sourceSkillId = s_workbench != null && s_workbench.EditorDefinition != null
                    ? s_workbench.EditorDefinition.SkillId
                    : null;
                ForgePermissionVerdict verdict = ForgePermission.Evaluate(isServer, isHost, isAdmin, allowPlayers, sourceSkillId);
                s_authorizeVerdict = verdict; // forge-audit §4.4（2a 单）：透出三态，供后续 UI 单按钮分叉读取
                // 15a 二轮 R3：拒绝键单源消费 verdict.ReasonKey（ForgePermission.Evaluate 产出），
                // 面板不再按 CanUse/CanCreate 重复挑键（两份挑键逻辑会漂移）；键在本函数内经 L.T 落人话。
                // forge-audit §4.4/坑15：CanCreate=false 不再是拒绝理由（改走待审队列 CanSubmit=true 路由），
                // 拒绝只保留矛盾输入（CanUse=false，CanSubmit 必 false）或独特技黑名单（CanSubmit=false）。
                if (!verdict.CanUse || !verdict.CanSubmit)
                {
                    denyReasonText = L.T(verdict.ReasonKey);
                    return false;
                }
                // 14 治理闸（v3.2 第 6 步起实装：14 写门口径，结构→lint（含积分硬上限 budget_over 红）→limits；拒绝带人话文案）
                string gateReason;
                string playerName = Player.m_localPlayer != null ? Player.m_localPlayer.GetPlayerName() : null;
                SkillDefV3 gateDef = s_workbench != null ? s_workbench.EditorDefinition : null;
                if (!ForgeGovernanceGate.DefaultGate.AllowCreation(playerName, gateDef, out gateReason))
                {
                    denyReasonText = string.IsNullOrEmpty(gateReason) ? L.T(ForgePermission.KeyDenied) : gateReason;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                // 点击态一次性调用（非每帧路径），无需 once 闩；fail-closed：取值异常视为无权限
                s_authorizeVerdict = default;
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 创造权限判定失败：" + e.Message);
                denyReasonText = L.T(ForgePermission.KeyDenied);
                return false;
            }
        }

        /// <summary>最近一次创造授权 verdict（CanUse/CanCreate/CanSubmit），供后续 UI 单按钮分叉读取。</summary>
        public static ForgePermissionVerdict LastAuthorizeVerdict => s_authorizeVerdict;

        private static void OnExportShare()
        {
            if (s_shareOverlay != null) s_shareOverlay.gameObject.SetActive(true);
            RefreshShareExport();
        }

        private static void OnImportShare()
        {
            if (s_shareOverlay != null) s_shareOverlay.gameObject.SetActive(true);
            if (s_shareResult != null) s_shareResult.text = "";
        }

        private static void OnCloseShare()
        {
            if (s_shareOverlay != null) s_shareOverlay.gameObject.SetActive(false);
        }

        /// <summary>导出：当前编辑定义 → 分享码 → 展示框（readOnly 可选中，另有复制按钮）。</summary>
        private static void RefreshShareExport()
        {
            if (s_shareCodeField != null) s_shareCodeField.text = "";
            if (s_shareResult != null) s_shareResult.text = "";
            SkillDefV3 def = s_workbench != null ? s_workbench.EditorDefinition : null;
            // 片 5c（H10/Q13）：「不开放修改/复制」涵盖导出——独特技源 id 命中即拒（同拦，不留后门）。
            if (def != null && ForgeUniqueSkillCatalog.IsUnique(def.SkillId))
            {
                if (s_shareResult != null) s_shareResult.text = L.T(ForgeUniqueSkillCatalog.LockReasonKey);
                return;
            }
            ShareCodeEncodeResult result;
            try
            {
                result = SkillShareCode.Encode(def); // NaN/Infinity → ArgumentException 上抛（与 Serialize 同契约）
            }
            catch (ArgumentException e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 分享码导出失败：" + e.Message);
                if (s_shareResult != null) s_shareResult.text = L.T(SkillShareCode.KeyExportInvalid);
                return;
            }
            if (!result.Ok)
            {
                if (s_shareResult != null) s_shareResult.text = ShareResultText(result.ErrorKey, result.Detail);
                return;
            }
            if (s_shareCodeField != null) s_shareCodeField.text = result.Code;
            if (s_shareResult != null) s_shareResult.text = L.F("forge_share_export_ok", result.Code.Length);
        }

        private static void OnCopyShareCode()
        {
            string code = s_shareCodeField != null ? s_shareCodeField.text : "";
            if (string.IsNullOrEmpty(code)) return;
            try
            {
                GUIUtility.systemCopyBuffer = code;
                if (s_shareResult != null) s_shareResult.text = L.T("forge_share_copied");
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 分享码复制失败：" + e.Message);
                if (s_shareResult != null) s_shareResult.text = L.T("forge_share_copy_failed");
            }
        }

        private static void OnPasteShareCode()
        {
            if (s_shareImportField == null) return;
            try
            {
                s_shareImportField.text = GUIUtility.systemCopyBuffer ?? "";
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 分享码粘贴失败：" + e.Message);
            }
        }

        /// <summary>导入：解码 → 04 lint+钳制（与保存到库同口径双闸）→ 填编辑器（换模板六点刷新通路）。</summary>
        private static void OnConfirmShareImport()
        {
            if (s_shareResult == null) return;
            string code = s_shareImportField != null ? s_shareImportField.text : "";
            // 15a 回修 MAJ-2：Core Decode 零 catch 按设计上抛——恶意构造可自算校验和 + 垃圾 deflate 载荷，
            // 先校验后解压也挡不住（DeflateStream.Read 抛 InvalidDataException）。异常只在面板点击路径
            // catch 转人话（LogWarning + 结果槽文案，非空非静默，Gate b 口径）。
            ShareCodeDecodeResult decoded;
            try
            {
                decoded = SkillShareCode.Decode(code);
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 分享码解码失败：" + e.Message);
                s_shareResult.text = L.T(SkillShareCode.KeyCorrupt);
                return;
            }
            if (!decoded.Ok)
            {
                s_shareResult.text = ShareResultText(decoded.ErrorKey, decoded.Detail);
                return;
            }
            if (s_workbench == null)
            {
                s_shareResult.text = L.T(SkillShareCode.KeyBadJson);
                return;
            }
            SkillDefV3 def = decoded.Def;
            // 与 OnSaveToLibrary 同口径：编辑器口径（含预算注入）→ 自定义库口径（skill_id 形态判红）
            // P1-4 销账：选项单源 = 治理档 LintOptions(RuntimeLimits)（写门/入池门/编辑器三处同源）
            SkillDefLintReport report = SkillForgeEditing.LintForEdit(def, s_workbench.BaselineSkillIds, s_workbench.CollectLibraryDefs(), SkillForgeEditing.BudgetLintOptions());
            if (!report.CanSave) { s_shareResult.text = ShareLintText(report); return; }
            SkillDefLintReport customGate = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
            if (!customGate.CanSave) { s_shareResult.text = ShareLintText(customGate); return; }

            s_workbench.ApplyEditorDefinition(def);
            s_presence = SkillForgeStagePresence.FromDef(def);
            s_selectedPayloadIndex = -1; // 换定义收起展开的效果块
            s_selectedCard = SkillForgeCardKind.Common;
            // 紧跟小批 F-1（2026-12-15）：导入 = 开新编辑会话，清两会话账（镜像 ResetEditorForDefinition；
            // 否则上一会话的「已处理 / 作者手改」旧账会抑制 ③ 自动清零与提示）。
            s_sessionOneShotAuthorEdited = false;
            s_sessionDrainDefaultsHandled = false;
            s_compositionRowState.Clear(); // 增删段批：分享码导入 = 新编辑会话，镜像 ResetEditorForDefinition 清空行记忆
            ResetHistory();
            RefreshEditor();
            // 导入的 def 不在模板目录（Selected==null），RefreshEditor 会显示「未选择模板」+空态引导——
            // 按导入语义修正：编辑器名显示导入技能，空态引导隐藏（卡片流已按 EditorDefinition 渲染）。
            if (s_editorName != null) s_editorName.text = "正在编辑：" + def.Name + "（分享码导入）";
            if (s_emptyHint != null) s_emptyHint.gameObject.SetActive(false);
            // 15a：走「改参」通路刷新（AfterEdit 内部刷新描述/预算 + TryRefreshAimPreview——
            // 21 单六点挂接通路复用，不另起直调，与换模板/改参完全同路径）。
            AfterEdit(def, null);
            if (s_shareImportField != null) s_shareImportField.text = "";
            // 15a C27 越界提示：与成功文案同语句拼接（探针返回追加串、追加在后），越界文案不再被整段覆盖
            // （源码锁钉死该拼接，见 ForgePermissionShareCodeTests.PanelLock_C27BoundsHintMergedIntoSuccessText）。
            s_shareResult.text = L.F("forge_share_import_ok", def.SkillId) + ProbeImportBoundsHint();
        }

        /// <summary>
        /// 15a C27 人话提示槽：导入成功填编辑器后探「当前选点」是否越界；越界仅提示不阻断（导入填编辑器不落地）。
        /// 判定纯函数归 06 R2 接线——AimBoundsProbeRegistry 默认宽容探针恒 Ok，现状零提示、零行为变化。
        /// 返回追加文案（空串=无越界/探测失败）；由调用方拼接在成功文案之后——
        /// 15a 回修 MAJ-1：禁止调用方对结果槽整段覆盖（覆盖写法会被源码锁判红）。
        /// </summary>
        private static string ProbeImportBoundsHint()
        {
            try
            {
                Player p = Player.m_localPlayer;
                if (p == null) return "";
                AimBoundsVerdict verdict = AimBoundsProbeRegistry.Probe(p.transform.position + p.transform.forward);
                if (verdict.OutOfBounds)
                {
                    return "\n" + L.F("forge_share_bounds", verdict.Reason);
                }
                return "";
            }
            catch (Exception e)
            {
                // 点击态一次性调用（非每帧路径），无需 once 闩
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 导入越界提示探测失败：" + e.Message);
                return "";
            }
        }

        /// <summary>错误键/详情 → 人话（带参键走 L.F，无参键走 L.T）。</summary>
        private static string ShareResultText(string errorKey, string detail)
        {
            if (string.IsNullOrEmpty(errorKey)) return "";
            return string.IsNullOrEmpty(detail) ? L.T(errorKey) : L.F(errorKey, detail);
        }

        /// <summary>lint 红闸拦截文案：有红字原因走 InterceptionMessage 包裹，无红边界兜底通用文案（与保存拦截同口径）。</summary>
        private static string ShareLintText(SkillDefLintReport report)
        {
            string msg = SkillForgeEditing.InterceptionMessage(report);
            return string.IsNullOrEmpty(msg) ? L.T("forge_share_lint_generic") : L.F("forge_share_lint", msg);
        }

        private static void BuildShareOverlay()
        {
            s_shareOverlay = DdUiKit.NewRect(s_overlay, "ShareOverlay", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            s_shareOverlay.offsetMin = Vector2.zero;
            s_shareOverlay.offsetMax = Vector2.zero;
            s_shareOverlay.SetAsLastSibling();

            var backdrop = DdUiKit.NewBackdrop(s_shareOverlay, "Backdrop", new Color(0f, 0f, 0f, 0.82f), true);
            var backdropBtn = backdrop.gameObject.AddComponent<Button>();
            s_shareBackdropBtn = backdropBtn;
            backdropBtn.targetGraphic = backdrop;
            backdropBtn.onClick.AddListener(OnCloseShare);

            var box = DdUiKit.NewWoodCenteredPanel(s_shareOverlay, "Box", new Vector2(720f, 320f), 5f, 4f);   // r28：木纹 + litpanel
            DdUiKit.PaintDialogBox(box);   // B32：弹窗盒 card + cardBd 2px（tokens §3）

            var title = DdUiKit.NativeText(box, "Title", new Vector2(16f, 14f), new Vector2(400f, 24f),
                18, DdUiKit.UiReskin.Gold, TextAnchor.MiddleLeft, false);
            if (title != null) title.fontStyle = FontStyles.Bold;
            if (title != null) title.text = "分享码（导出 / 导入）";

            var closeBtn = ForgeTab(box, "ShareCloseBtn", "关闭",
                new Vector2(720f - 16f - 64f, 8f), new Vector2(64f, 28f), 12, out TMP_Text _);
            s_shareCloseBtn = closeBtn;
            if (closeBtn != null)
            {
                closeBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                closeBtn.onClick.AddListener(OnCloseShare);
            }

            DdUiKit.NativeDivider(box, "DivTitle", new Vector2(16f, 44f), 720f - 32f);

            // 导出行：生成 → 展示框（readOnly 可选中）→ 复制
            var exportLabel = DdUiKit.NativeText(box, "ExportLabel", new Vector2(16f, 56f), new Vector2(300f, 20f),
                12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            if (exportLabel != null) exportLabel.text = "导出当前技能为分享码：";

            var exportBtn = ForgeTab(box, "ShareGenBtn", "生成分享码",
                new Vector2(16f, 82f), new Vector2(96f, 26f), 12, out TMP_Text _);
            s_shareWriteBtn = exportBtn;
            if (exportBtn != null)
            {
                exportBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                exportBtn.onClick.AddListener(RefreshShareExport);
            }

            s_shareCodeField = BuildShareTextField(box, "ShareCodeField", new Vector2(120f, 82f), new Vector2(492f, 26f), true);

            var copyBtn = ForgeTab(box, "ShareCopyBtn", "复制",
                new Vector2(720f - 16f - 76f, 82f), new Vector2(76f, 26f), 12, out TMP_Text _);
            s_shareCopyBtn = copyBtn;
            if (copyBtn != null)
            {
                copyBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                copyBtn.onClick.AddListener(OnCopyShareCode);
            }

            // 导入行：粘贴框 + 粘贴 + 导入
            var importLabel = DdUiKit.NativeText(box, "ImportLabel", new Vector2(16f, 124f), new Vector2(300f, 20f),
                12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            if (importLabel != null) importLabel.text = "粘贴分享码后点导入：";

            s_shareImportField = BuildShareTextField(box, "ShareImportField", new Vector2(16f, 150f), new Vector2(468f, 26f), false);

            var pasteBtn = ForgeTab(box, "SharePasteBtn", "粘贴",
                new Vector2(720f - 16f - 172f, 150f), new Vector2(76f, 26f), 12, out TMP_Text _);
            s_sharePasteBtn = pasteBtn;
            if (pasteBtn != null)
            {
                pasteBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                pasteBtn.onClick.AddListener(OnPasteShareCode);
            }

            var importBtn = ForgeTab(box, "ShareImportGoBtn", "导入",
                new Vector2(720f - 16f - 88f, 150f), new Vector2(88f, 26f), 12, out TMP_Text _);
            s_shareImportGoBtn = importBtn;
            if (importBtn != null)
            {
                importBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                importBtn.onClick.AddListener(OnConfirmShareImport);
            }

            // 结果/错误文案区
            s_shareResult = DdUiKit.NativeText(box, "ShareResult", new Vector2(16f, 188f), new Vector2(688f, 112f),
                11, DdUiKit.NativePalette.BodyText, TextAnchor.UpperLeft, false);
            if (s_shareResult != null)
            {
                s_shareResult.enableAutoSizing = false;
                s_shareResult.textWrappingMode = TextWrappingModes.Normal;
                s_shareResult.text = "";
            }

            s_shareOverlay.gameObject.SetActive(false);
        }

        /// <summary>弹窗单行输入框（readOnly=展示可选中；导入框粘贴 Ctrl+V 原生可用）。</summary>
        private static TMP_InputField BuildShareTextField(RectTransform parent, string name, Vector2 pos, Vector2 size, bool readOnly)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.NativePalette.CardGlassFill, DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);   // r28：玻璃输入框
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;

            var text = DdUiKit.NativeText(root, "Text", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft, false);
            if (text != null)
            {
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }

            var ph = DdUiKit.NativeText(root, "Placeholder", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                12, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
            if (ph != null)
            {
                ph.text = readOnly ? "点「生成分享码」后此处显示分享码（可选中复制）" : "在此粘贴分享码（Ctrl+V），或点右侧「粘贴」";
                ph.enableAutoSizing = false;
                ph.textWrappingMode = TextWrappingModes.NoWrap;
                ph.overflowMode = TextOverflowModes.Ellipsis;
            }

            if (text == null || ph == null)
            {
                UnityEngine.Object.Destroy(root.gameObject);
                return null;
            }

            var field = root.gameObject.AddComponent<TMP_InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.image = bg;
            // 15a 二轮 R5：0 = 不限长（TMP_InputField 语义）。导入框不得按 MaxEncodedChars 硬截断——
            // 截断会把超长粘贴截成损坏码走 corrupt 路径，KeyTooLong 专属人话永远不可达；
            // 超长输入原样进 Decode → KeyTooLong（带 Detail 上限值）→ ShareResultText 落人话。
            // 导出框 readOnly 仅展示，不受影响。
            field.characterLimit = 0;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.readOnly = readOnly;
            return field;
        }

        private static void LoadSavedCustoms()
        {
            if (s_workbench == null) return;
            var saved = SkillForgeLibraryStore.LoadAll();
            if (saved.Count == 0) return;

            // 单次遍历建 skill_id → 目录条目索引（防 Query(null,"") O(n²)）
            var bySkillId = new Dictionary<string, SkillTemplate>(StringComparer.Ordinal);
            var all = s_workbench.Templates;
            for (int i = 0; i < all.Count; i++)
            {
                var t = all[i];
                if (t != null && t.Definition != null && !string.IsNullOrEmpty(t.Definition.SkillId))
                    bySkillId[t.Definition.SkillId] = t;
            }
            var existing = s_workbench.CollectTemplateIds();

            for (int i = 0; i < saved.Count; i++)
            {
                var def = saved[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                // 12b2 G7：已存定义进目录前过同一道 lint 门（与 12a 注册表门同口径：红跳过 + 人话日志去重）。
                // 为何加载侧也要拦：磁盘上的存量坏件（基线形态 id、delivery 缺必需键等）不该再进目录被当成可用技能，
                // 但也不得静默消失——每条只警告一次，玩家/服主能按提示修。
                // P1-4 销账：选项单源 = 治理档 LintOptions(RuntimeLimits)（写门/入池门/编辑器三处同源）
                var lint = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
                if (!lint.CanSave)
                {
                    NoteSkippedLibraryDef(def, lint);
                    continue;
                }
                string error;
                var fresh = SkillForgeEditing.WrapCustomForCatalog(def, existing, out error);
                if (fresh == null) continue;
                SkillTemplate prior;
                if (bySkillId.TryGetValue(def.SkillId, out prior))
                {
                    // §8 P0-2 第二道保险（片 1′）：换轨后基线 id 带变体后缀，同名存量自定义会命中基线条目 ⇒ 禁改写。
                    if (prior.Source == SkillTemplateSource.Baseline) { SkillForgeBaselineLoader.NoteRejectedBaselineOverwrite(def.SkillId); continue; }
                    prior.Definition = fresh.Definition; prior.Meta = fresh.Meta; // 再保存：更新已有目录条目（保留 Id，避免旧定义残留 + _2 后缀漂移）
                    continue;
                }
                if (s_workbench.AddTemplate(fresh))
                {
                    existing.Add(fresh.Id);
                    bySkillId[def.SkillId] = fresh;
                }
            }
        }

        // 12b2 G7：被 lint 红拦下的已存定义（按 skill_id 去重，避开每次打开面板刷屏）
        private static readonly HashSet<string> s_lintSkippedLibraryDefs = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 12b2 G7：已存定义进目录被拦时的人话日志（与 12a 注册表门同一套「不静默」口径）。
        /// 只报首条红字（含规则码 + 原因 + 建议值），并告知怎么修。
        /// </summary>
        private static void NoteSkippedLibraryDef(SkillDefV3 def, SkillDefLintReport report)
        {
            string id = def != null ? (def.SkillId ?? "") : "";
            if (!s_lintSkippedLibraryDefs.Add(id)) return;
            if (DouluoPlugin.Log == null) return;
            string reason = "";
            if (report != null)
            {
                for (int i = 0; i < report.Issues.Count; i++)
                {
                    var issue = report.Issues[i];
                    if (issue.Severity != SkillDefLintSeverity.Red) continue;
                    reason = "（" + issue.Code + "）" + issue.Message
                        + (string.IsNullOrEmpty(issue.Suggestion) ? "" : "；建议：" + issue.Suggestion);
                    break;
                }
            }
            DouluoPlugin.Log.LogWarning("[SkillForge] 已存定义「" + id + "」校验未过，未加载到技能目录"
                + (reason.Length > 0 ? reason : "（存在校验错误）") + "；请在工坊修好后重新保存");
        }

        /// <summary>
        /// R3-b/C09：载入已落盘的另存为模板（目录内一模板一文件）。
        /// 必须在 <see cref="LoadSavedCustoms"/> 之后调：定义库回来的是「由定义重新派生」的元数据（类别启发式/自动描述），
        /// 而磁盘模板带的是用户自选的类别/标签/预览/预算与交互默认包，同 ID 时以磁盘为准覆盖，否则用户选择一重启就丢。
        /// 幂等：重复 Open 只会把同 ID 条目覆盖成同一份磁盘真值。
        /// </summary>
        /// <param name="keepInMemoryDefinition">
        /// true = 内存里的定义比磁盘模板快照新（「保存到定义库」路径刚按编辑区落盘）：磁盘真值照旧回写元数据/交互包，
        /// 但定义不退回另存那一刻的快照；面板打开路径传 false，四字段全按磁盘真值覆盖。
        /// </param>
        private static void LoadSavedTemplates(bool keepInMemoryDefinition = false)
        {
            if (s_workbench == null) return;
            var saved = SkillForgeTemplateStore.LoadAll();
            if (saved.Count == 0) return;

            var byId = new Dictionary<string, SkillTemplate>(StringComparer.Ordinal);
            var all = s_workbench.Templates;
            for (int i = 0; i < all.Count; i++)
            {
                var t = all[i];
                if (t != null && !string.IsNullOrEmpty(t.Id)) byId[t.Id] = t;
            }

            for (int i = 0; i < saved.Count; i++)
            {
                var t = saved[i];
                SkillTemplate prior = null;
                if (t != null && !string.IsNullOrEmpty(t.Id)) byId.TryGetValue(t.Id, out prior);

                switch (SkillForgeTemplateMerge.Decide(prior, t))
                {
                    case SkillForgeTemplateMergeAction.OverrideInPlace:
                    {
                        // 保留目录位置（左栏排序不飘），只把磁盘真值（用户自选类别/标签/预览/交互包）写回
                        var inMemoryDef = prior.Definition; // 「保存到定义库」路径：定义比模板快照新，回写后复位
                        SkillForgeTemplateMerge.Apply(prior, t);
                        if (keepInMemoryDefinition && inMemoryDef != null) prior.Definition = inMemoryDef;
                        break;
                    }
                    case SkillForgeTemplateMergeAction.Add:
                        if (s_workbench.AddTemplate(t)) byId[t.Id] = t;
                        break;
                    default:
                        if (DouluoPlugin.Log != null)
                        {
                            string label = t == null ? "(空条目)" : (string.IsNullOrEmpty(t.Id) ? "(无 id)" : t.Id);
                            DouluoPlugin.Log.LogWarning(prior != null
                                ? "[SkillForge] 模板文件 ID 与内置模板冲突，已跳过：" + label
                                : "[SkillForge] 模板文件缺少 id 或内嵌定义，已跳过：" + label);
                        }
                        break;
                }
            }
        }


        /// <summary>
        /// B7（D10 / spec §7.2-7.3）：客机只读缓存里的服务器定义入目录（来源=服务器，左栏带「下载到本地」钮）。
        /// 客机不再把服务器定义写进本地库 ⇒ 不用靠 LoadSavedCustoms 看到它们；缓存未就绪/空时不做事。
        /// </summary>
        private static void LoadClientCacheCustoms()
        {
            if (s_workbench == null) return;
            var cached = SkillRegistrySyncRuntime.ClientCache;
            if (!cached.Ready) return;
            var defs = cached.Definitions;
            if (defs == null || defs.Count == 0) return;

            var existing = s_workbench.CollectTemplateIds();
            for (int i = 0; i < defs.Count; i++)
            {
                var def = defs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                // 与 LoadSavedCustoms 同口径：进目录前过同一道 lint 门（红跳过 + 人话日志去重）
                var lint = SkillDefV3Lint.LintSingle(def, SkillGovernanceRules.LintOptions(SkillGovernanceRules.RuntimeLimits));
                if (!lint.CanSave)
                {
                    NoteSkippedLibraryDef(def, lint);
                    continue;
                }
                string error;
                var fresh = SkillForgeEditing.WrapCustomForCatalog(def, existing, out error);
                if (fresh == null) continue;
                if (s_workbench.UpdateCustomBySkillId(def.SkillId, fresh)) continue;
                if (s_workbench.AddTemplate(fresh)) existing.Add(fresh.Id);
            }
        }


        // ============================================================================================
        // 原语 helper：搜索框（TMP_InputField）+ 横向滚动（卡片流）
        // ============================================================================================

        private static TMP_InputField BuildSearchField(RectTransform parent, string name, Vector2 pos, Vector2 size)
        {
            var root = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            root.anchoredPosition = new Vector2(pos.x, -pos.y);
            root.sizeDelta = size;

            var bg = DdUiKit.NewImage(root, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero,
                DdUiKit.UiReskin.SearchBg, DdUiKit.RoundSprite(4f), Image.Type.Sliced, true);   // B34：输入框底 searchBg（tokens §3）
            bg.rectTransform.anchorMin = Vector2.zero;
            bg.rectTransform.anchorMax = Vector2.one;
            bg.rectTransform.offsetMin = Vector2.zero;
            bg.rectTransform.offsetMax = Vector2.zero;
            DdUiKit.NewHollowImage(root, "Border", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
                Vector2.zero, Vector2.zero, DdUiKit.UiReskin.InputBd, 4f, 1f, false);

            // C 搜索不过滤修复（M8-20）：legacy InputField 在 Valheim 新输入系统下 onValueChanged 不逐键触发，
            // 改用 TMP_InputField（其 onValueChanged 逐键可靠触发）。文本/占位用 NativeText（TMP 克隆），
            // 与面板其余标签同字体链；textComponent raycastTarget=false，点击落 bg image 由 InputField 承接。
            var text = DdUiKit.NativeText(root, "Text", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.White, TextAnchor.MiddleLeft, false);
            if (text != null)
            {
                text.text = "";
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }

            var ph = DdUiKit.NativeText(root, "Placeholder", new Vector2(8f, 0f), new Vector2(size.x - 16f, size.y),
                13, DdUiKit.UiReskin.PhCol, TextAnchor.MiddleLeft, false);
            if (ph != null)
            {
                ph.text = "搜索模板（名称/预览/标签）…";
                ph.enableAutoSizing = false;
                ph.textWrappingMode = TextWrappingModes.NoWrap;
                ph.overflowMode = TextOverflowModes.Ellipsis;
            }

            // 极端回退：NativeText 双回退到 null（无 TMP 模板也无默认字体）时弃用搜索框，避免挂空 textComponent。
            if (text == null || ph == null)
            {
                UnityEngine.Object.Destroy(root.gameObject);
                return null;
            }

            var field = root.gameObject.AddComponent<TMP_InputField>();
            field.textComponent = text;
            field.placeholder = ph;
            field.image = bg;
            field.characterLimit = 48;
            field.lineType = TMP_InputField.LineType.SingleLine;
            return field;
        }

        private static void StretchChild(Text text, float left, float top, float right, float bottom)
        {
            if (text == null) return;
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            text.rectTransform.offsetMin = new Vector2(left, bottom);
            text.rectTransform.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>底部渐隐带（Fix 8）：N 条同色半透明条，从透明渐到实底，覆盖滚动区底缘，末行渐隐不硬裁。</summary>
        private static void AddBottomFade(Transform box, float x, float width, float y, float height, Color solid)
        {
            if (box == null || height <= 0f) return;
            const int steps = 4;
            float stripH = height / steps;
            for (int i = 0; i < steps; i++)
            {
                float t = (i + 1f) / steps;
                var strip = DdUiKit.NewImage(box, "BottomFade" + i,
                    new Vector2(0f, 0f), new Vector2(0f, 0f),
                    new Vector2(x, y + i * stripH), new Vector2(width, stripH + 0.5f),
                    new Color(solid.r, solid.g, solid.b, t), null, Image.Type.Simple, false);
                strip.transform.SetAsLastSibling();
            }
        }

        private static ScrollRect BuildHorizontalScroll(Transform parent, string name, Vector2 pos, Vector2 size, out RectTransform contentOut)
        {
            var box = DdUiKit.NewRect(parent, name, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            box.anchoredPosition = new Vector2(pos.x, -pos.y);
            box.sizeDelta = size;

            var frame = DdUiKit.NewImage(box, "Frame", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                new Vector2(size.x + 2f, size.y + 2f), DdUiKit.NativePalette.FrameWeak, DdUiKit.RoundSprite(3f), Image.Type.Sliced, false);
            frame.transform.SetAsFirstSibling();

            var bg = DdUiKit.NewImage(box, "Bg", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size,
                DdUiKit.NativePalette.ScrollWoodFill, DdUiKit.RoundSprite(3f), Image.Type.Sliced, true);   // r28：标准列表底（卡片流）

            var scroll = box.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = true;
            scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.inertia = true;
            scroll.scrollSensitivity = 24f;

            var viewport = DdUiKit.NewRect(box, "Viewport", Vector2.zero, Vector2.one, new Vector2(0f, 1f));
            viewport.offsetMin = new Vector2(4f, 10f); // 底部留横向滚动条位（25c D1）
            viewport.offsetMax = new Vector2(-4f, -4f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var content = DdUiKit.NewRect(viewport, "Content", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f));
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0f, size.y - 14f); // 对齐 viewport 高度（减滚动条留位），卡片底不裁

            // 25c D1：底部横向滚动条（可见指示，方向 LeftToRight；对齐 NativeScrollBox 纵向滚动条范式）
            var hbar = DdUiKit.NewRect(box, "HScrollbar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f));
            hbar.offsetMin = new Vector2(4f, 2f);
            hbar.offsetMax = new Vector2(-4f, 9f);
            var hTrack = hbar.gameObject.AddComponent<Image>();
            hTrack.color = DdUiKit.K(DdUiKit.NativePalette.BronzeTrack);
            hTrack.sprite = DdUiKit.RoundSprite(2f);
            hTrack.type = Image.Type.Sliced;
            hTrack.raycastTarget = true;
            var hSlide = DdUiKit.NewRect(hbar, "SlidingArea", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            hSlide.offsetMin = Vector2.zero;
            hSlide.offsetMax = Vector2.zero;
            var hHandle = DdUiKit.NewRect(hSlide, "Handle", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f));
            hHandle.offsetMin = new Vector2(1f, 0.5f);
            hHandle.offsetMax = new Vector2(-1f, -0.5f);
            var hHandleImg = hHandle.gameObject.AddComponent<Image>();
            hHandleImg.color = DdUiKit.K(DdUiKit.NativePalette.FrameHi);
            hHandleImg.sprite = DdUiKit.RoundSprite(2f);
            hHandleImg.type = Image.Type.Sliced;
            hHandleImg.raycastTarget = true;
            var hsb = hbar.gameObject.AddComponent<Scrollbar>();
            hsb.handleRect = hHandle;
            hsb.targetGraphic = hHandleImg;
            hsb.direction = Scrollbar.Direction.LeftToRight;
            hsb.value = 0f;

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontalScrollbar = hsb;
            scroll.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

            // M8-28 C03：卡片流横向 ScrollRect 也挂滚轮兜底。feeder 的横向分支（23#Bug3「横向用宽度差」）
            // 本已实现，只缺这个挂载点。
            // 实测口径（R2-A-r2 订正）：CardFlowScroll(y116~254) 与 ParamScroll(y280~502) 都是 s_panelRoot 的
            // 并列兄弟，两者之间没有外层 ScrollRect 兜底 → 此前指针落在卡片流区时滚轮没有任何滚动容器消费，
            // 是死区（并非「被下方参数面板的纵向滚动吃掉」，参数面板只在自己 viewport 内接收）。
            // 指针落在本 viewport 内才消费（DdWheelScrollRules.ShouldConsumeWheel），单格口径，不抢归面板滚轮。
            box.gameObject.AddComponent<DdWheelScrollFeeder>();

            contentOut = content;
            return scroll;
        }

        // ============================================================================================
        // 片 5b-1：meta 驱动层渲染器（目标 / 触发 / 投送 / 被动层共用骨架）
        //   控件种类 7 族（ForgeControlKind）→ UI 组件：
        //     Select → 下拉（enum 中文名取 meta.EnumValues）/ Toggle → 开/关钮 / Slider·Number·Text → 输入框
        //     Composite → 留给效果块批次（composition 复合控件）/ Hidden → 不渲染
        //   读写唯一入口 = ForgePanelLayerMap.TryRead/TryWrite（禁面板直接摸 schema 字段，防 NRE 与写偏）；
        //   条件显示唯一入口 = ForgeVisibleWhenEvaluator（经 ForgePanelLayerNav 组装快照）。
        // ============================================================================================

        private static void BuildMetaLayerEditor(RectTransform content, SkillDefV3 def, string layer)
        {
            if (content == null || def == null || string.IsNullOrEmpty(layer)) return;
            ForgeVisibleContext ctx = ForgePanelLayerNav.BuildContext(def);
            if (!ForgeVisibleWhenEvaluator.IsLayerVisible(layer, ctx))
            {
                BuildHintRow(content, "MetaHiddenRow", "该层在当前技能类型下不适用（在基础卡的「技能类型」下拉里切换）");
                return;
            }

            if (string.Equals(layer, ForgeFieldMetaTable.LayerTrigger, StringComparison.Ordinal))
            {
                BuildHintRow(content, "MetaTriggerHint", ForgePanelLayerNav.TriggerMechanismHint());
            }
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                && def.Targeting == SkillTargeting.AlliesRadius)
            {
                BuildHintRow(content, "MetaTargetHint", ForgePanelLayerNav.TargetMechanismHint());
            }
            // 批 C P3c：空目标提示改挂目标卡（原先挂顶层 targeting 行旁；顶层撤了，提示不能跟着消失——
            // 「自增益载荷 + 空目标 = 静默无效果」是作者最容易踩的一脚）。
            if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                && string.Equals(SkillForgeFieldAccess.GetValue(def, "targeting"), "none", StringComparison.Ordinal))
            {
                BuildHintRow(content, "WarnTargetingNone", SkillForgeFieldWarnings.TargetingNone);
            }
            // 批 C P4（必填禁保存）：投送卡 / 被动卡的「缺：X」提示行 —— 与卡片红点、保存置灰同源（lint 红码 → 本卡）。
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal))
            {
                BuildRequiredHintRow(content, SkillForgeCardKind.Delivery, -1);
            }
            else if (string.Equals(layer, ForgeFieldMetaTable.LayerPassive, StringComparison.Ordinal))
            {
                BuildRequiredHintRow(content, SkillForgeCardKind.Passive, -1);
            }

            List<ForgeFieldMeta> fields = ForgePanelLayerNav.FieldsOf(def, layer, ctx);
            for (int i = 0; i < fields.Count; i++)
            {
                // 被动层两条动态行（effects.stat / effects.value）由专段多行渲染器负责（行键=属性），不走单值行。
                if (IsPassiveEffectDynamicRow(layer, fields[i])) continue;
                // 批 C P3a（A1 去重）：根层区段接管的四键由 BuildRootYearBoostSection 单独渲（带派生文案/上限提示），
                // common meta 这条路径必须跳过，否则同一张基础卡里出现两个写同一 wire 的入口。
                if (SkillForgeFieldLayering.IsHandledByRootSection(fields[i].Field)) continue;
                BuildMetaFieldRow(content, def, layer, fields[i]);
            }

            if (string.Equals(layer, ForgeFieldMetaTable.LayerPassive, StringComparison.Ordinal))
            {
                BuildPassiveEffectRows(content, def);
            }

            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal))
            {
                BuildMetaDeliveryExtras(content, def, ctx);
            }

            // D1：meta 不认识的存量额外键只读展示（写侧永不触碰）
            string extra = ForgePanelLayerNav.ExtraKeysSummary(def, layer);
            if (extra != null)
            {
                // 批 C P3c（撤专家 raw 同批改口）：旧字典编辑器已整簇删除 ⇒ 旧文案承诺的「可在旧编辑器里改」
                // 已经是一句谎话。这些键现在**没有任何编辑入口**（写侧永不触碰，见 ForgePanelLayerNav.ExtraKeysSummary
                // 注释），文案必须如实说「只读」，否则作者会去找一个不存在的编辑器。
                BuildHintRow(content, "MetaExtraHint", "额外参数（保留中只读，面板不可改）：" + extra);
            }
        }

        /// <summary>
        /// 投送层尾部：机制说明 + 禁格禁因 + 当前载体子层参数（projectile 13 键 / zone 7 / chain 2 / 自身位移 6 键，
        /// 后者 = effect.dash 子层，模块组装化批 B4 接通 —— 此前 HasDashBlock 全仓零消费，位移参数在面板里根本无处可改）
        /// + 簇 B 异值提示。
        /// 全部字段仍走 BuildMetaFieldRow（TryRead/TryWrite 单源），本方法只排布。
        /// </summary>
        private static void BuildMetaDeliveryExtras(RectTransform content, SkillDefV3 def, ForgeVisibleContext ctx)
        {
            BuildHintRow(content, "MetaDeliveryMechanism", ForgePanelLayerNav.DeliveryMechanismHint());

            List<ForgeTriggerDeliveryBlock> blocked;
            ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
            if (blocked.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < blocked.Count; i++)
                {
                    if (i > 0) sb.Append("；");
                    sb.Append(ForgePanelLayerNav.LabelOf(ForgeFieldMetaTable.LayerDeliveryCommon, "kind", blocked[i].Delivery))
                      .Append("不可选（").Append(blocked[i].Reason).Append("）");
                }
                BuildHintRow(content, "MetaDeliveryBlocked", "受限组合：" + sb);
            }

            string sub = ForgePanelLayerNav.DeliverySublayerOf(def);
            if (sub == null) return;

            if (ForgePanelLayerNav.IsEmpowerLaunchCarrier(def))
            {
                BuildHintRow(content, "MetaLaunchHint",
                    "附带投射物：只开放 launch 词表能真实生效的 4 个参数（速度 / 判定球半径 / 穿透 / 数量）。");
            }

            List<ForgeFieldMeta> subFields = ForgePanelLayerNav.FieldsOf(def, sub, ctx);
            for (int i = 0; i < subFields.Count; i++)
            {
                BuildMetaFieldRow(content, def, sub, subFields[i]);
            }

            if (string.Equals(sub, ForgeFieldMetaTable.LayerDeliveryZone, StringComparison.Ordinal)
                && ForgePanelLayerMap.ZoneRadiusKeysDiverge(def))
            {
                BuildHintRow(content, "MetaZoneRadiusHint", "注意：区域半径由投送参数独立承载（两份值不一致，当前显示投送侧值）");
            }

            if (string.Equals(sub, ForgeFieldMetaTable.LayerDeliveryZone, StringComparison.Ordinal))
            {
                // UX 批 D-22（2026-12-15 尘拍 P7=B）：三行区域 drain 费率的诚实注记（开关技持续时间不计加成）
                // 此前只在 meta.ScoreRule（docs/schema）可见；这里复用 Core 单源常量（去前导「；」），禁第二份字面。
                string zoneRateNote = SkillIntegralRates.ZoneToggleDurationNote.TrimStart('；');
                if (zoneRateNote.Length > 0) BuildHintRow(content, "MetaZoneRateNote", zoneRateNote);
            }

        }

        /// <summary>
        /// 被动容器行（批 C P3c）：**被动模式 / 触发几率 / 内置冷却**三键。
        /// <para>为什么必须在本卡：这三个键住 def 根（<c>PassiveMode</c> / <c>PassiveChance</c> / <c>PassiveIcd</c>），
        /// 撤顶层前只有「无卡 → 75 键平铺」那一屏有它们的行；撤顶层后若不搬进来，**被动模式直接失去唯一入口**
        /// （新建被动技能永远设不成「事件型」，而事件/常驻是两条完全不同的运行路径）。</para>
        /// <para>条件门全部委托 Core 单源，面板不写第二份判据：
        /// <c>PassiveDefParamRules.IsChanceConsumed</c>（会掷点的路径）/ <c>PassiveEventGateRules.SupportsIcd</c>
        /// （离散事件触发器才吃内置冷却）。**不被消费 ≠ 藏起来**：存量值非缺省时照样露行 + 一句「引擎不消费」，
        /// 否则作者看得见 lint 黄却找不到可改的行（比假控件更糟）。</para>
        /// <para>主动侧不渲——主动技能的 chance/icd 全仓零读者（诚实闸门，B10 施工前实读核）。</para>
        /// </summary>
        /// <summary>
        /// fix 批 2 · D-18（尘拍板 = 甲）：被动模式**只读反射行**。
        /// <para>为什么只读：mode 与 trigger 是完全划分（<see cref="SkillV2Enums.AllowedTriggers"/>），写侧改 trigger 时
        /// 已反查同步 <c>def.PassiveMode</c>（<see cref="ForgePanelLayerMap"/> 的 PassiveTrigger 分支，逐字未改）；
        /// 面板再给一个可编辑下拉只会造出「两个入口互相打架、其中一边必落 lint 红」的错觉面。</para>
        /// <para>为什么仍建 ControlRow 族籍（审察 B-7）：<c>forge.ctlselect{i}</c> 族谓词要求
        /// <c>row.Control != null &amp;&amp; ControlKind == Select</c>，若不填 Control，本行会被族排除 ⇒ 族下标整体错位、
        /// 探针锁读不到本行。故保留 <c>row.Control</c>（Select / field="mode"）+ <c>row.Field</c> + 入 <c>s_controlRows</c>，
        /// 只把按钮设成不可点（真灰档），不挂 onClick。</para>
        /// </summary>
        private static void BuildPassiveModeReadonlyRow(RectTransform content, SkillDefV3 def, SkillDefFieldMeta modeMeta)
        {
            var row = NewRow(content, "PassiveModeRow");
            row.Field = "mode";
            // 族籍保留：Control 非空且 Select ⇒ forge.ctlselect 族仍认本行（只是不可点）。派生值走 Core 单源。
            row.Control = SkillForgeFieldControls.BuildControl(modeMeta,
                SkillV2Enums.ToWire(SkillV2Enums.ModeForTrigger(def.PassiveTrigger)));
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = "被动模式（自动）";
            row.Button = ForgeTab(row.Root, "Btn", PassiveModeReflection.Text(def.PassiveTrigger),
                new Vector2(158f, 2f), new Vector2(242f, ParamPanelRowHeight - 4f), 11, out row.ButtonLabel);
            if (row.Button != null)
            {
                row.Button.interactable = false;
                row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                // 不可点外观由 ForgeTab 的动作按钮外观接管（2026-12-19 方案 A），不再单独调 SetDisabledLookDim。
            }
            s_controlRows.Add(row);
        }

        private static void BuildPassiveContainerRows(RectTransform content, SkillDefV3 def)
        {
            if (content == null || def == null || def.Kind != SkillDefKind.Passive) return;

            // ① 被动模式（permanent 常驻 / event 事件）：**只读反射行**（fix 批 2 · D-18 尘拍板 = 甲）。
            //    模式是「生效条件」的完全划分派生值（写侧改 trigger 时反查同步 mode）⇒ 不再给可编辑入口。
            SkillDefFieldMeta modeMeta;
            if (SkillDefFieldMetaTable.TryGet("mode", out modeMeta))
            {
                BuildPassiveModeReadonlyRow(content, def, modeMeta);
            }

            // ② 触发几率（五档下拉 100%/75%/50%/25%/10%，wire 仍 0~1）：只有会掷点的路径（事件型 / 背刺条件型）才真正消费。
            bool chanceConsumed = PassiveDefParamRules.IsChanceConsumed(def.PassiveMode, def.PassiveTrigger);
            bool chanceEdited = chanceConsumed || Math.Abs(def.PassiveChance - 1f) > 1e-4f;
            if (chanceEdited)
            {
                SkillDefFieldMeta chanceMeta;
                if (SkillDefFieldMetaTable.TryGet("chance", out chanceMeta))
                {
                    BuildControlRow(content, "PassiveChanceRow",
                        SkillForgeFieldControls.BuildControl(chanceMeta, SkillForgeFieldAccess.GetValue(def, "chance")));
                }
                if (!chanceConsumed)
                {
                    BuildHintRow(content, "PassiveChanceUnusedHint",
                        "当前模式下引擎不掷触发几率（只有事件型 / 背刺条件型会掷）——改了不生效");
                }
            }

            // ③ 内置冷却（秒；0 = 每触发独立）：只有离散事件触发器吃，状态型触发器引擎忽略。
            bool icdSupported = PassiveEventGateRules.SupportsIcd(def.PassiveTrigger);
            if (icdSupported || def.PassiveIcd > 0f)
            {
                SkillDefFieldMeta icdMeta;
                if (SkillDefFieldMetaTable.TryGet("icd", out icdMeta))
                {
                    BuildControlRow(content, "PassiveIcdRow",
                        SkillForgeFieldControls.BuildControl(icdMeta, SkillForgeFieldAccess.GetValue(def, "icd")));
                }
                if (!icdSupported)
                {
                    BuildHintRow(content, "PassiveIcdUnsupportedHint",
                        "当前触发类型不消费内置冷却（引擎按 0 处理）——可改的行留在这里是为了让你能清掉存量值");
                }
            }
        }

        /// <summary>被动层动态行判定（单源 = 绑定槽 PassiveEffectDynamic；行键=属性，非单值行）。</summary>
        private static bool IsPassiveEffectDynamicRow(string layer, ForgeFieldMeta meta)
        {
            if (meta == null || !string.Equals(layer, ForgeFieldMetaTable.LayerPassive, StringComparison.Ordinal)) return false;
            ForgeLayerBinding b = ForgePanelLayerMap.Find(layer, meta.Field);
            return b != null && b.Slot == ForgeV3Slot.PassiveEffectDynamic;
        }

        /// <summary>
        /// 被动层属性多行（片 5b-2 / M4 + D3）：passive_effects 逐行 = 属性下拉（meta effects.stat 枚举，
        /// 单源 = ForgeStatVocabulary.PassiveOptions 35 值）+ 数值 + 删除键；尾部一行「新增属性」。
        /// 写侧只经 <see cref="ForgePanelLayerMap.TryWritePassiveEffect"/>（属性即行键，行内 value 成对）。
        /// attack_pct（被动白名单 36 = 35 + attack_pct）不在 35 下拉里 ⇒ 存量键**名不可改/不可删**（行标签写「存量·名不可改」），
        /// 但**数值可编辑**（写侧 TryWritePassiveEffect 放行）——标签必须与行为一致（片 5c 文案瑕疵收口）。
        /// </summary>
        private static void BuildPassiveEffectRows(RectTransform content, SkillDefV3 def)
        {
            if (content == null || def == null) return;
            ForgeFieldMeta statMeta = null;
            List<ForgeFieldMeta> metaRows = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerPassive);
            for (int i = 0; i < metaRows.Count; i++)
            {
                if (string.Equals(metaRows[i].Field, "effects.stat", StringComparison.Ordinal)) statMeta = metaRows[i];
            }
            if (statMeta == null) return;

            var options = new List<string>();
            for (int i = 0; i < statMeta.EnumValues.Length; i++) options.Add(statMeta.EnumValues[i].Wire);
            if (options.Count == 0) return;

            // 批 C P3c：attack_pct 与 damage_pct 同槽的提示改挂被动动态行段头（原先挂顶层 passive_effects 行旁，
            // 撤顶层后那条行没了）。文案仍走单源 SkillForgeFieldWarnings.TextOf("passive_effects")。
            // D-39：改为**条件渲染**——只有真写了 attack_pct 才提示（此前的「无条件常显」在只写 damage_pct 时纯噪音）。
            if (def.PassiveEffects != null && def.PassiveEffects.ContainsKey(PassiveSlotKeys.AttackPctWire))
            {
                BuildFieldWarningRow(content, "passive_effects");
            }

            var keys = new List<string>();
            if (def.PassiveEffects != null)
            {
                foreach (KeyValuePair<string, string> kv in def.PassiveEffects) keys.Add(kv.Key);
            }
            keys.Sort(StringComparer.Ordinal);

            for (int i = 0; i < keys.Count; i++)
            {
                BuildPassiveStatRow(content, def, keys[i], options);
            }

            // 键数递减只读提示（被动平衡批 2）：文案单源 = PassiveSlotKeys.CountFactorHintText，
            // 与工坊参数表 notes 同一处；**不进自动描述**（描述讲效果，不讲额度/账单）。
            BuildHintRow(content, "PassiveCountFactorHint", PassiveSlotKeys.CountFactorHintText);

            // 玩家说明（尘拍 2026-12-25 换新说法）：魂环年份放大最高 ×1.6 / 真身被动 ×2（不再写免费/不计分）。
            // 文案单源 = PassiveEffectRates.PlayerGrowthFreeNote（元数据 notes / 平衡面板同一处）；
            // **不进 GeneratePassive 自动描述**（P1a/P1b 共 103 处精确串锁会翻，且描述讲效果不讲账单）。
            BuildHintRow(content, "PassiveGrowthFreeHint", PassiveEffectRates.PlayerGrowthFreeNote);
            // 2026-12-23：触发折扣与触发几率说明（数字现取 PassiveEffectRates 常量，禁在此另写折扣字面量）
            BuildHintRow(content, "PassiveTriggerDiscountHint",
                PassiveEffectRates.TriggerDiscountText() + "。" + PassiveEffectRates.ChanceDiscountText() + "。");

            // 尾部「新增属性」行：下拉选属性 + 数值 + ＋（值必须显式填写，不替玩家编值）
            string addWire = s_passiveAddStat;
            if (string.IsNullOrEmpty(addWire) || !options.Contains(addWire)) addWire = options[0];
            s_passiveAddStat = addWire;

            var addRow = NewRow(content, "PassiveStatAddRow");
            addRow.Label = DdUiKit.NativeText(addRow.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (addRow.Label != null) addRow.Label.text = "新增属性行";
            addRow.Error = DdUiKit.NativeText(addRow.Root, "Error", new Vector2(366f, 4f), new Vector2(210f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (addRow.Error != null) addRow.Error.text = "";

            var addStatBtn = ForgeTab(addRow.Root, "Stat", ForgePanelLayerNav.StatLabel(addWire),
                new Vector2(158f, 2f), new Vector2(104f, 22f), 11, out TMP_Text addStatLabel);
            addRow.Button = addStatBtn;
            if (addStatBtn != null)
            {
                addStatBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                DdUiKit.AttachDropdownCaret(addStatBtn);
                addStatBtn.onClick.AddListener(delegate
                {
                    OpenEnumDropdown(addStatBtn.GetComponent<RectTransform>(), addStatLabel, options, s_passiveAddStat,
                        wire => ForgePanelLayerNav.StatLabel(wire),
                        wire =>
                        {
                            s_passiveAddStat = wire;
                            RebuildParamPanel();
                        });
                });
            }
            if (addStatBtn != null) s_metaRowBtns.Add(addStatBtn); // dd_uiprobe 族（forge.metarow）
            s_passiveAddValueInput = BuildRawInput(addRow.Root, "Val", 266f, 70f, "", "数值");
            var addBtn = ForgeTab(addRow.Root, "Add", "＋", new Vector2(340f, 2f), new Vector2(22f, 22f), 12, out TMP_Text _);
            if (addBtn != null)
            {
                addBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                addBtn.onClick.AddListener(delegate { OnPassiveEffectAdd(def, addRow); });
                s_metaRowBtns.Add(addBtn); // dd_uiprobe 族（forge.metarow）
            }
            s_controlRows.Add(addRow);
        }

        /// <summary>单条被动属性行（属性下拉 + 数值 + ×；非 35 值的存量键 = 只读行，不给改名/删除）。</summary>
        private static void BuildPassiveStatRow(RectTransform content, SkillDefV3 def, string key, List<string> options)
        {
            string value;
            ForgePanelLayerMap.TryReadPassiveEffect(def, key, out value);
            bool listed = options.Contains(key);
            // C 平衡批 C2：暂锁行（下拉已摘 ⇒ listed=false）——只读保留 + 提示 + 仍可删除（O-11=(a)）。
            bool locked = PassiveLockedStatRules.IsLockedStatWire(key);

            var row = NewRow(content, "PassiveStatRow_" + key);
            row.Field = "passive_effects." + key;
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (row.Label != null)
            {
                row.Label.text = locked
                    ? ForgePanelLayerNav.StatLabel(key) + "（暂锁）"
                    : (listed ? ForgePanelLayerNav.StatLabel(key) : ForgePanelLayerNav.StatLabel(key) + "（存量·名不可改）");
            }
            // UX 批 D-44（2026-12-15 尘拍 P9=A）：Error 起点 340 与 Del（x340 宽 22，右界 362）重叠 ⇒
            // 改 x=366 宽 201（366+201=567=ContentWidthFor(RightW)），提示小字不再压 × 删除键。
            row.Error = DdUiKit.NativeText(row.Root, "Error", new Vector2(366f, 4f), new Vector2(201f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (row.Error != null) row.Error.text = locked ? PassiveLockedStatRules.HintText : "";

            if (listed)
            {
                row.Button = ForgeTab(row.Root, "Stat", ForgePanelLayerNav.StatLabel(key),
                    new Vector2(158f, 2f), new Vector2(104f, 22f), 11, out row.ButtonLabel);
                if (row.Button != null)
                {
                    row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                    DdUiKit.AttachDropdownCaret(row.Button);
                    string capturedKey = key;
                    row.Button.onClick.AddListener(delegate
                    {
                        OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), row.ButtonLabel, options,
                            capturedKey, wire => ForgePanelLayerNav.StatLabel(wire),
                            wire => OnPassiveEffectRename(def, row, capturedKey, wire));
                    });
                    s_metaRowBtns.Add(row.Button); // dd_uiprobe 族（forge.metarow）
                }
            }
            else
            {
                var fixedBtn = ForgeTab(row.Root, "Fixed", "（非下拉属性）",
                    new Vector2(158f, 2f), new Vector2(104f, 22f), 10, out TMP_Text _);
                if (fixedBtn != null) fixedBtn.interactable = false;
            }

            row.Input = BuildRawInput(row.Root, "Val", 266f, 70f, value ?? "", "数值");
            string captured = key;
            if (row.Input != null && locked)
            {
                // 暂锁行：现值照常显示，但不可改（C2-c②）；删除键仍可用（C2-c④）
                row.Input.interactable = false;
            }
            if (row.Input != null)
            {
                row.Input.onEndEdit.AddListener(delegate
                {
                    if (locked)
                    {
                        row.Input.text = value ?? "";
                        SetRowError(row, PassiveLockedStatRules.HintText);
                        return;
                    }
                    string v = row.Input.text == null ? "" : row.Input.text.Trim();
                    float parsed;
                    if (v.Length == 0 || !SkillParamSyntax.TryParseNumber(v, out parsed))
                    {
                        row.Input.text = value ?? "";
                        SetRowError(row, "数值必须是数字，已恢复");
                        return;
                    }
                    // 改已有行也吃写侧帽（批 5 落地 / 批 6 下沉 Core）：判据单源 = PassiveWriteCapRules.ValidateEdit
                    //（内部转调 PassiveSlotKeys.DeclaredCap = 基础帽「内置最大 × 4」× 键数系数 f(n)，n = 当前行数）。
                    // 下沉动因：面板是宿主类、tests 只能做 token 锁（判据被 +1e9 改坏仍绿）⇒ 现在有行为锁。
                    float writeCap;
                    var editStatus = PassiveWriteCapRules.ValidateEdit(def, captured, parsed, out writeCap);
                    if (editStatus == PassiveWriteCapRules.Status.RowLimit)
                    {
                        row.Input.text = value ?? "";
                        SetRowError(row, "属性最多 " + SkillParamRules.MaxPassiveEffects + " 行（先删行再改值）");
                        return;
                    }
                    if (editStatus == PassiveWriteCapRules.Status.RowOverCap)
                    {
                        row.Input.text = value ?? "";
                        SetRowError(row, "该属性上限 ±" + ForgePanelLayerNav.FormatNumber(writeCap)
                            + PassiveWriteCapRules.CapHint(captured, def.PassiveEffects == null ? 1 : def.PassiveEffects.Count)
                            + "，已恢复");
                        return;
                    }
                    if (!ForgePanelLayerMap.TryWritePassiveEffect(def, captured, v))
                    {
                        row.Input.text = value ?? "";
                        SetRowError(row, "该属性行不可写");
                        return;
                    }
                    SetRowError(row, "");
                    AfterEdit(def, null);
                    RebuildLint();
                    RebuildCardFlow();
                });
            }

            if (listed || locked)
            {
                var delBtn = ForgeTab(row.Root, "Del", "×", new Vector2(340f, 2f), new Vector2(22f, 22f), 12, out TMP_Text _);
                if (delBtn != null)
                {
                    delBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                    s_metaRowBtns.Add(delBtn); // dd_uiprobe 族（forge.metarow）
                    delBtn.onClick.AddListener(delegate
                    {
                        if (!ForgePanelLayerMap.TryWritePassiveEffect(def, captured, "")) return;
                        AfterEdit(def, null);
                        RebuildLint();
                        RebuildCardFlow();
                        RebuildParamPanel();
                    });
                }
            }
            s_controlRows.Add(row);
        }

        /// <summary>被动属性行改名（行键=属性）：先删旧键再写新键；目标键已存在则拒绝（不静默覆盖）。</summary>
        private static void OnPassiveEffectRename(SkillDefV3 def, ControlRow row, string oldKey, string newKey)
        {
            if (def == null || string.IsNullOrEmpty(newKey)) return;
            if (string.Equals(oldKey, newKey, StringComparison.Ordinal)) return;
            if (def.PassiveEffects != null && def.PassiveEffects.ContainsKey(newKey))
            {
                SetRowError(row, "该属性行已存在（改它的数值即可）");
                return;
            }
            string value;
            ForgePanelLayerMap.TryReadPassiveEffect(def, oldKey, out value);
            if (!ForgePanelLayerMap.TryWritePassiveEffect(def, newKey, string.IsNullOrEmpty(value) ? "0" : value))
            {
                SetRowError(row, "该属性行不可写");
                return;
            }
            ForgePanelLayerMap.TryWritePassiveEffect(def, oldKey, "");
            SetRowError(row, "");
            AfterEdit(def, null);
            RebuildLint();
            RebuildCardFlow();
            RebuildParamPanel();
        }

        /// <summary>新增被动属性行：属性 = 下拉当前值，数值 = 输入框；数值必须显式填写（不替玩家编值）。</summary>
        private static void OnPassiveEffectAdd(SkillDefV3 def, ControlRow row)
        {
            if (def == null) return;
            string key = s_passiveAddStat;
            string raw = s_passiveAddValueInput != null && s_passiveAddValueInput.text != null
                ? s_passiveAddValueInput.text.Trim() : "";
            if (string.IsNullOrEmpty(key))
            {
                SetRowError(row, "先选属性");
                return;
            }
            if (raw.Length == 0)
            {
                SetRowError(row, "先填数值");
                return;
            }
            float parsed;
            if (!SkillParamSyntax.TryParseNumber(raw, out parsed))
            {
                SetRowError(row, "数值必须是数字");
                return;
            }
            if (def.PassiveEffects != null && def.PassiveEffects.ContainsKey(key))
            {
                SetRowError(row, "该属性行已存在（改它的数值即可）");
                return;
            }
            // 键数上限（单源 SkillParamRules.MaxPassiveEffects）：第 4 行在这里就拒，不让它先写进定义再被 lint/入池打回。
            if (def.PassiveEffects != null && def.PassiveEffects.Count >= SkillParamRules.MaxPassiveEffects)
            {
                SetRowError(row, "属性最多 " + SkillParamRules.MaxPassiveEffects + " 行（删一行才可再加）");
                return;
            }
            // 写侧帽（批 6 D1，单源 = PassiveWriteCapRules.ValidateAdd）：
            //   ① 新行按**加行后**的键数 f(count+1) 判帽（旧版用 DeclaredCapBase = f(1)，比解析层宽 ⇒ 写得进、入池被拒收）；
            //   ② 加行会让已有行的帽一起变紧 ⇒ **回查全部已有行**，任何一行越帽就整笔拒（保持原状，不半写）。
            float declaredCap;
            string offendingWire;
            float offendingValue;
            var addStatus = PassiveWriteCapRules.ValidateAdd(def, key, parsed, out declaredCap, out offendingWire, out offendingValue);
            if (addStatus == PassiveWriteCapRules.Status.RowLimit)
            {
                SetRowError(row, "属性最多 " + SkillParamRules.MaxPassiveEffects + " 行（删一行才可再加）");
                return;
            }
            if (addStatus == PassiveWriteCapRules.Status.RowOverCap)
            {
                SetRowError(row, "该属性上限 ±" + ForgePanelLayerNav.FormatNumber(declaredCap)
                    + PassiveWriteCapRules.CapHint(key, (def.PassiveEffects == null ? 0 : def.PassiveEffects.Count) + 1));
                return;
            }
            if (addStatus == PassiveWriteCapRules.Status.ExistingRowOverCap)
            {
                SetRowError(row, "加这行后 " + ForgePanelLayerNav.StatLabel(offendingWire) + " 上限降到 ±"
                    + ForgePanelLayerNav.FormatNumber(declaredCap) + "，已有值 " + ForgePanelLayerNav.FormatNumber(offendingValue)
                    + " 越帽（先把它改小）");
                return;
            }
            if (!ForgePanelLayerMap.TryWritePassiveEffect(def, key, raw))
            {
                SetRowError(row, "该属性行不可写");
                return;
            }
            SetRowError(row, "");
            AfterEdit(def, null);
            RebuildLint();
            RebuildCardFlow();
            RebuildParamPanel();
        }

        /// <summary>
        /// 批 C P5（下拉统一 · R3 预裁）：legacy 目标类型的**只读行**（`world_terrain` / `none`）。
        /// <para>为何不给下拉：`world_terrain` 是 7 条独特技的隐藏 verbatim 通道（目标几何由 special_handler 内部消费），
        /// 一旦被下拉写回就丢几何；`none` 是空目标旧口径（自增益类载荷静默失效）。两者都只展示、不改写。
        /// 这里**不登记 s_metaRowBtns**：`forge.metarow{i}` 族的判据是 ExpectEnabled，
        /// 把一个恒禁用的钮塞进去就是造一条必红的假族（与诚实闸门相反）。</para>
        /// </summary>
        private static void BuildTargetingLegacyRow(ControlRow row, string wire)
        {
            var legacyBtn = ForgeTab(row.Root, "Legacy", ForgePanelLayerNav.LegacyTargetLabel(wire),
                new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out TMP_Text _);
            if (legacyBtn != null)
            {
                legacyBtn.interactable = false;
                legacyBtn.navigation = new Navigation { mode = Navigation.Mode.None };
            }
        }

        private static void BuildMetaFieldRow(RectTransform content, SkillDefV3 def, string layer, ForgeFieldMeta meta, int payloadIndex = -1)
        {
            if (meta.Control == ForgeControlKind.Hidden) return; // 系统自动填值：不渲染（写侧不得默认值覆盖存量）
            if (meta.Control == ForgeControlKind.Composite) return; // 复合控件：composition 在效果块编辑器里专行渲染（5b-2）

            // fix 批 4 · D-09（甲案）：**字典槽**（target_params / delivery_params / payloads[].params /
            // delivery.zone.radius 优先序 / passive_condition 五类）缺键 ⇒ 显示空（不回填缺省）——
            // 缺省只对「运行期真的按缺省生效」的槽成立；字典槽缺键 = 数据没写（lint 会红、编译会失败），
            // 回填会造出「红说缺 duration、框里却有 8」的双重误导（D-09 根因）。
            // 例外（审察 B-3）：**Toggle 控件行保留回填**——blink_pierce（PayloadParam，def:"1"）缺键时
            // 运行期有效值=开，空回退会显示假「关」，那正是本单要治的病类；其余字典 Toggle def 全 0，回填无害。
            ForgeLayerBinding binding = ForgePanelLayerMap.Find(layer, meta.Field);
            bool dictSlot = SkillForgeMetaDisplay.IsDictSlot(binding) && meta.Control != ForgeControlKind.Toggle;

            string current;
            bool read;
            if (payloadIndex >= 0)
            {
                read = ForgePanelLayerMap.TryRead(def, layer, meta.Field, payloadIndex, out current);
            }
            else
            {
                read = ForgePanelLayerMap.TryRead(def, layer, meta.Field, out current);
            }
            if (!read || current == null)
                current = dictSlot ? "" : meta.Default ?? "";
            current = ForgePanelLayerNav.MetaVisibleValue(layer, meta.Field, current);

            var row = NewRow(content, "MetaRow_" + meta.Layer.Replace('.', '_') + "_" + meta.Field.Replace('.', '_'));
            row.Field = layer + "/" + meta.Field;
            row.PayloadIndex = payloadIndex; // fix 批 4 · D-09：块下标入行（行级字典键提示的判据③）
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = MetaFieldLabel(meta);
            row.Error = DdUiKit.NativeText(row.Root, "Error", new Vector2(406f, 4f), new Vector2(178f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (row.Error != null) row.Error.text = "";

            // projectile 造型是复合键（shape_kind + shape 成对写 weapon_prefab/prefab）：
            // 片 5b-2 D-2 起走成对写控件（TryWriteCompositeProjectileShape 单源），禁单键直写。
            // （binding 已在方法头部按 D-09 字典槽判定取好，此处不重复 Find。）
            bool compositeShape = binding != null && binding.Slot == ForgeV3Slot.CompositeProjectileShape;

            // 批 C P5（下拉统一·R3 预裁）：目标类型只剩 7 个可编辑值（单源 ForgePanelLayerNav.AllowedTargetingKinds）。
            // 存量 legacy 值（world_terrain / none）**不给下拉**：world_terrain 是 7 条独特技的 verbatim 通道，
            // 一旦被下拉写回就丢目标几何；none 是空目标旧口径（选中它会让自增益载荷静默失效）。
            // 两者只渲一行只读 legacy 行（值本身一字不动，写侧完全不参与）。
            // 批 C P5：引导扣什么（drain_resource）假下拉已删——meta 行改 Hidden（恒魂力，无可选值）⇒ 本节不再有特例。
            bool legacyTargeting = string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                                   && string.Equals(meta.Field, "kind", StringComparison.Ordinal)
                                   && ForgePanelLayerNav.IsLegacyTargetingKind(current);

            if (legacyTargeting)
            {
                BuildTargetingLegacyRow(row, current);
                s_controlRows.Add(row);
                return;
            }
            if (compositeShape)
            {
                BuildProjectileShapeRow(row, def, layer, meta);
                if (row.Button != null) s_metaRowBtns.Add(row.Button); // dd_uiprobe 族（forge.metarow）
                s_controlRows.Add(row);
                return;
            }

            switch (meta.Control)
            {
                case ForgeControlKind.Select:
                    {
                        bool hasOptions = meta.EnumValues.Length > 0;
                        string shown = hasOptions
                            ? ForgePanelLayerNav.LabelOf(layer, meta.Field, current)
                            : (string.IsNullOrEmpty(current) ? "（手填）" : current);
                        if (string.IsNullOrEmpty(shown)) shown = "（未设）";
                        row.Button = ForgeTab(row.Root, "Btn", shown,
                            new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out row.ButtonLabel);
                        if (row.Button != null)
                        {
                            row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                            if (!hasOptions)
                            {
                                // CatalogRef（如 shape）暂无目录下拉 ⇒ 自由文本输入（写侧仍走 TryWrite 校验）
                                row.Button.gameObject.SetActive(false);
                                row.Input = BuildRawInput(row.Root, "Input", 158f, 242f, current, "点填值");
                                AttachMetaInputCommit(row, def, layer, meta);
                                break;
                            }
                            DdUiKit.AttachDropdownCaret(row.Button);
                            var metaSelectBtn = row.Button;
                            metaSelectBtn.onClick.AddListener(delegate { OpenMetaEnumDropdown(row, layer, meta, payloadIndex); });
                        }
                        break;
                    }
                case ForgeControlKind.Toggle:
                    {
                        bool on = string.Equals(current, "1", StringComparison.Ordinal)
                                  || string.Equals(current, "true", StringComparison.Ordinal);
                        row.Button = ForgeTab(row.Root, "Btn", on ? "开" : "关",
                            new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out row.ButtonLabel);
                        if (row.Button != null)
                        {
                            row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                            var metaToggleBtn = row.Button;
                            metaToggleBtn.onClick.AddListener(delegate { OnMetaToggleCycle(row, layer, meta, payloadIndex); });
                        }
                        break;
                    }
                default: // Slider / Number / Text
                    // fix 批 4 · D-09：字典槽的占位明说「缺省 X（未设置）」（原来的「0~60 秒」只讲值域，
                    // 看不出这个框现在是空的、运行期会吃缺省）；非字典槽维持范围提示。
                    row.Input = BuildRawInput(row.Root, "Input", 158f, 242f, current,
                        dictSlot ? SkillForgeMetaDisplay.MissingPlaceholder(meta) : MetaRangeHint(meta));
                    AttachMetaInputCommit(row, def, layer, meta, payloadIndex);
                    break;
            }

            if (row.Button != null) s_metaRowBtns.Add(row.Button); // dd_uiprobe 族（forge.metarow）
            // fix 批 4 · D-09 伴修：meta 行此前**完全没有**行级「缺：X」接线；先补刷再入容器
            // （与 BuildControlRow 同范式）——字典键缺失（delivery_params.<key> / payloads[i].params.<key>）
            // 现在能在行右侧看到「缺：<键名>」，不用只靠卡上红点猜。
            ApplyRequiredRowHint(row);
            s_controlRows.Add(row);
            // 基础卡文案批（2026-12-21 · FINAL-copy-spec §2）：common/根层 meta 行的「字段下方提示行」挂点。
            // 按「层 + 字段」做键（SkillForgeFieldHints.MetaTextOf）——`charges` 在 common 与 trigger 重名、
            // `type` 跨四层重名，只按字段名会张冠李戴；只登记 common 层 7 键，其余层一律 null 不渲染。
            string metaHint = SkillForgeFieldHints.MetaTextOf(layer, meta.Field);
            if (!string.IsNullOrEmpty(metaHint))
            {
                BuildHintRow(content, "MetaHint_" + meta.Layer.Replace('.', '_') + "_" + meta.Field.Replace('.', '_'), metaHint);
            }
        }

        /// <summary>meta 数值/文本输入提交（走 TryWrite；非法回弹 + 行内红字）。</summary>
        private static void AttachMetaInputCommit(ControlRow row, SkillDefV3 def, string layer, ForgeFieldMeta meta, int payloadIndex = -1)
        {
            if (row == null || row.Input == null) return;
            row.Input.onEndEdit.AddListener(delegate
            {
                string v = row.Input.text == null ? "" : row.Input.text.Trim();
                string previous;
                bool read;
                if (payloadIndex >= 0)
                {
                    read = ForgePanelLayerMap.TryRead(def, layer, meta.Field, payloadIndex, out previous);
                }
                else
                {
                    read = ForgePanelLayerMap.TryRead(def, layer, meta.Field, out previous);
                }
                // fix 批 4 · D-09：与 BuildMetaFieldRow **同判定**（回弹基线也走「字典槽缺键 = 空」，
                // 否则非法输入后输入框会自己跳出一个数据里并不存在的缺省值）；Toggle 例外同 B-3。
                bool dictSlot = SkillForgeMetaDisplay.IsDictSlot(ForgePanelLayerMap.Find(layer, meta.Field))
                                && meta.Control != ForgeControlKind.Toggle;
                if (!read || previous == null)
                    previous = dictSlot ? "" : meta.Default ?? "";
                previous = ForgePanelLayerNav.MetaVisibleValue(layer, meta.Field, previous);

                bool numeric = meta.Control == ForgeControlKind.Slider || meta.Control == ForgeControlKind.Number;
                if (numeric && v.Length > 0)
                {
                    float parsed;
                    if (!SkillParamSyntax.TryParseNumber(v, out parsed))
                    {
                        row.Input.text = previous;
                        SetRowError(row, "必须是数字，已恢复");
                        return;
                    }
                    if (meta.Min.HasValue && parsed < meta.Min.Value)
                    {
                        row.Input.text = previous;
                        SetRowError(row, "不得小于 " + ForgePanelLayerNav.FormatNumber(meta.Min.Value));
                        return;
                    }
                    if (meta.Max.HasValue && parsed > meta.Max.Value)
                    {
                        row.Input.text = previous;
                        SetRowError(row, "不得大于 " + ForgePanelLayerNav.FormatNumber(meta.Max.Value));
                        return;
                    }
                }

                bool write;
                if (payloadIndex >= 0)
                {
                    write = ForgePanelLayerMap.TryWrite(def, layer, meta.Field, payloadIndex, v);
                }
                else
                {
                    write = ForgePanelLayerMap.TryWrite(def, layer, meta.Field, v);
                }
                if (!write)
                {
                    row.Input.text = previous;
                    SetRowError(row, "当前技能/触发组合下该值不可写");
                    return;
                }
                SetRowError(row, "");
                // 紧跟小批③（2026-12-14）：作者手改一次性代价字段 ⇒ 记会话账（后续设持续扣时不再自动清零）。
                if (SkillCostPressureRules.IsOneShotMetaField(layer, meta.Field))
                    s_sessionOneShotAuthorEdited = true;
                // 紧跟小批③：设/改 drain 类字段并提交后跑一次「一次性缺省 10 自动清 0」决定表（幂等 + 可撤销）。
                // 改 def 在 AfterEdit 之前 ⇒ 同一条历史快照同时含『drain 值 + 魂力清 0』，点撤销两值同回。
                SkillCostPressureRules.DrainOneShotDefaultsOutcome drainOutcome =
                    SkillCostPressureRules.DrainOneShotDefaultsOutcome.None;
                if (SkillCostPressureRules.IsDrainMetaField(layer, meta.Field))
                {
                    drainOutcome = SkillCostPressureRules.ApplyDrainOneShotDefaults(
                        def, s_sessionOneShotAuthorEdited, s_sessionDrainDefaultsHandled);
                    if (drainOutcome == SkillCostPressureRules.DrainOneShotDefaultsOutcome.Cleared
                        || drainOutcome == SkillCostPressureRules.DrainOneShotDefaultsOutcome.KeptExplicit)
                    {
                        s_sessionDrainDefaultsHandled = true; // 幂等：同一次编辑不重复通知
                    }
                }
                AfterEdit(def, null);
                RebuildLint();
                string drainLintText = s_lintText != null ? s_lintText.text : "";
                RebuildCardFlow(); // 摘要会跟着数变
                string drainNotice = SkillCostPressureRules.DrainOneShotDefaultsNotice(drainOutcome);
                if (drainNotice.Length > 0 && s_lintText != null)
                {
                    SetLintText(SkillForgeEditing.MergeLintAndNotice(drainLintText, drainNotice));
                }
                ApplyRequiredRowHint(row); // R-s2 s2b：meta 提交后行级「缺：X」当拍刷新
            });
        }

        /// <summary>meta 下拉展开（选项 = meta 枚举 wire；投送载体按矩阵过滤 + 禁因另行列）。</summary>
        private static void OpenMetaEnumDropdown(ControlRow row, string layer, ForgeFieldMeta meta, int payloadIndex = -1)
        {
            if (s_workbench == null || row == null || row.Button == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;

            var options = new List<string>();
            if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal)
                && string.Equals(meta.Field, "kind", StringComparison.Ordinal))
            {
                List<ForgeTriggerDeliveryBlock> blocked;
                options = ForgePanelLayerNav.AllowedDeliveryKinds(def, out blocked);
            }
            else if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                     && string.Equals(meta.Field, "kind", StringComparison.Ordinal))
            {
                // 批 C P5（下拉统一）：目标类型的**唯一**可编辑集合（单源 ForgePanelLayerNav.AllowedTargetingKinds）。
                // 不走 meta.EnumValues 路径是为了把「默认视图（基础卡/机制卡）与专属视图同下拉内容」钉成结构事实：
                // 两边都读同一份 7 值，任一侧硬改都拉出两份真源（测试锁逐字比）。
                options = new List<string>(ForgePanelLayerNav.AllowedTargetingKinds);
            }
            else if (string.Equals(layer, ForgeFieldMetaTable.LayerEffectCommon, StringComparison.Ordinal)
                     && string.Equals(meta.Field, "timing", StringComparison.Ordinal))
            {
                // ⑤ per_tick 只对 damage / heal_resource 效果块开放（过滤单源 ForgePanelLayerNav.AllowedTimingWires，
                // 与写口 TryWritePayloadTiming / lint payload_timing_invalid 同一判据）
                options = ForgePanelLayerNav.AllowedTimingWires(def, payloadIndex);
            }
            else if (string.Equals(layer, ForgeFieldMetaTable.LayerEffectApplyBuff, StringComparison.Ordinal)
                     && string.Equals(meta.Field, "stat2", StringComparison.Ordinal))
            {
                // ①（补）副属性不能与主属性同槽位（计划编译硬拒「stat 与 stat2 是同一个属性」）：
                // 过滤单源 ForgePanelLayerNav.AllowedApplyBuffStat2Wires（与写口拒写 / lint 兜底同一判据）
                options = ForgePanelLayerNav.AllowedApplyBuffStat2Wires(def, payloadIndex);
            }
            else
            {
                for (int i = 0; i < meta.EnumValues.Length; i++) options.Add(meta.EnumValues[i].Wire);
            }
            if (options.Count == 0) return;

            string current;
            bool readOk;
            if (payloadIndex >= 0)
            {
                readOk = ForgePanelLayerMap.TryRead(def, layer, meta.Field, payloadIndex, out current);
            }
            else
            {
                readOk = ForgePanelLayerMap.TryRead(def, layer, meta.Field, out current);
            }
            // fix 批 4 · D-09：字典槽缺键不预选缺省项（展开时不得高亮到数据里并不存在的值）；
            // 空串 ⇒ 面板既有「（未设）」分支自然生效（本行是 Select，无 Toggle 例外面）。
            if (!readOk || current == null)
                current = SkillForgeMetaDisplay.IsDictSlot(ForgePanelLayerMap.Find(layer, meta.Field))
                    ? "" : meta.Default ?? "";
            current = ForgePanelLayerNav.MetaVisibleValue(layer, meta.Field, current);

            OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), row.ButtonLabel, options, current,
                wire => ForgePanelLayerNav.LabelOf(layer, meta.Field, wire),
                wire =>
                {
                    bool writeOk;
                    IList<string> sweptConditionKeys; // D-40：写 trigger 时被清掉的不再生效条件键（其余写入恒空）
                    if (payloadIndex >= 0)
                    {
                        writeOk = ForgePanelLayerMap.TryWrite(def, layer, meta.Field, payloadIndex, wire, out sweptConditionKeys);
                    }
                    else
                    {
                        writeOk = ForgePanelLayerMap.TryWrite(def, layer, meta.Field, wire, out sweptConditionKeys);
                    }
                    if (!writeOk)
                    {
                        SetRowError(row, "当前组合下不可写（可能还差前置效果块）");
                        return;
                    }
                    SetRowError(row, "");
                    // 批 C P3a：type 是卡片的集合开关（主动/被动卡不同）⇒ 改 type 后退回「无卡」，
                    // 否则会停在一张已经不存在的卡上（面板显示「该层不适用」的旧选中态）。
                    if (string.Equals(layer, ForgeFieldMetaTable.LayerCommon, StringComparison.Ordinal)
                        && string.Equals(meta.Field, "type", StringComparison.Ordinal))
                    {
                        s_selectedCard = SkillForgeCardKind.Common; // 改 type 后仍停在基础卡（卡集合变，其余卡复位）
                        s_selectedPayloadIndex = -1;
                    }
                    AfterEdit(def, null);
                    // R-s2 s2a：切换投送/瞄准主枚举后重建参数字典（清残留键 + 补种子键）——此前只有顶层
                    // Select（OnControlWireSelected）会 RebuildParamDictFor，meta 下拉写成功后从不重建 ⇒ 切「无载体」
                    // 后 duration/interval/speed 等残留键在现面板无行可删，lint 红永久卡死该卡（只能切回兼容载体间接解）。
                    // 顺序钉死：AfterEdit(快照) → RebuildParamDictFor → RebuildLint → RebuildCardFlow → RebuildParamPanel。
                    if (string.Equals(layer, ForgeFieldMetaTable.LayerDeliveryCommon, StringComparison.Ordinal)
                        && string.Equals(meta.Field, "kind", StringComparison.Ordinal))
                    {
                        SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery, SkillV2Enums.ToWire(def.Delivery));
                    }
                    else if (string.Equals(layer, ForgeFieldMetaTable.LayerTarget, StringComparison.Ordinal)
                             && string.Equals(meta.Field, "kind", StringComparison.Ordinal))
                    {
                        SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting, SkillV2Enums.ToWire(def.Targeting));
                    }
                    RebuildLint();
                    // D-45（2026-12-14）：落种后补刷新——积分行/描述必须按**落种后的**参数字典算，否则切目标枚举
                    // 当次积分按「缺键」估算（cone 缺 range 显示 10.4，下一次编辑才自纠）。
                    // 顺序契约（R-s2a）不动：仍 AfterEdit(快照) → RebuildParamDictFor → RebuildLint → 本补刷。
                    SkillForgeDescription.RefreshIfAuto(def);
                    RefreshDescAndBudget();
                    // D-40：lint 文本拍完快照，供末尾把「已清空条件键」通知拼在它前面
                    //（与「效果块种类切换」通知先例同一写法；RebuildCardFlow/RebuildParamPanel
                    // 实读不触 s_lintText/SetLintText、ApplyRequiredRowHint 只写行内 Error 槽 ⇒ 快照不会被后续重建失效）。
                    string lintText = s_lintText != null ? s_lintText.text : "";
                    RebuildCardFlow();
                    RebuildParamPanel(); // 可选参数随主枚举变 ⇒ 整层重渲
                    ApplyRequiredRowHint(row); // R-s2 s2b：切主枚举后行级「缺：X」当拍刷新
                    string sweepNotice = SkillForgeEditing.SweptConditionKeysNotice(sweptConditionKeys);
                    if (sweepNotice.Length > 0 && s_lintText != null)
                    {
                        SetLintText(SkillForgeEditing.MergeLintAndNotice(lintText, sweepNotice));
                    }
                });
        }

        /// <summary>meta 开关切换（0/1；写失败不改值）。</summary>
        private static void OnMetaToggleCycle(ControlRow row, string layer, ForgeFieldMeta meta, int payloadIndex = -1)
        {
            if (s_workbench == null) return;
            var def = s_workbench.EditorDefinition;
            if (def == null) return;
            string current;
            bool read;
            if (payloadIndex >= 0)
            {
                read = ForgePanelLayerMap.TryRead(def, layer, meta.Field, payloadIndex, out current);
            }
            else
            {
                read = ForgePanelLayerMap.TryRead(def, layer, meta.Field, out current);
            }
            // fix 批 4 · D-09（审察 B-3）：**Toggle 行保留缺省回填**——字典槽 Toggle（blink_pierce def:"1"）
            // 缺键时运行期有效值=开，空回退会显示假「关」；空回退只适用 Number / Slider / Text / Select。
            if (!read) current = meta.Default ?? "";
            current = ForgePanelLayerNav.MetaVisibleValue(layer, meta.Field, current);
            bool on = string.Equals(current, "1", StringComparison.Ordinal)
                      || string.Equals(current, "true", StringComparison.Ordinal);
            bool writeOk;
            string writeError = "";
            if (string.Equals(layer, ForgeFieldMetaTable.LayerEffectDamage, StringComparison.Ordinal)
                && string.Equals(meta.Field, "execute", StringComparison.Ordinal))
            {
                // F12 2A：即死开关走带原因重载——块满档伤害倍率不在处决倍率 [0.5,3] 区间时
                // **拒绝本次切换**（回弹开关），行尾红字明确提示先改区间（含「处决倍率上限3」）。
                writeOk = ForgePanelLayerMap.TryWriteExecuteToggle(def, !on, out writeError);
            }
            else if (payloadIndex >= 0)
            {
                writeOk = ForgePanelLayerMap.TryWrite(def, layer, meta.Field, payloadIndex, on ? "0" : "1");
            }
            else
            {
                writeOk = ForgePanelLayerMap.TryWrite(def, layer, meta.Field, on ? "0" : "1");
            }
            if (!writeOk)
            {
                SetRowError(row, string.IsNullOrEmpty(writeError) ? "当前组合下不可写" : writeError);
                return;
            }
            AfterEdit(def, null);
            RebuildLint();
            RebuildCardFlow();
            RebuildParamPanel(); // 开关可能带出/收起子字段（如 天降 → 生成高度）
        }

        // ============================================================================================
        // 片 5b-2：效果块 meta 编辑器（11 种按 kind 自动生成；按选中块下标读写，多同种块不写偏）
        //   通用渲染器复用 BuildMetaFieldRow（控件闭集 7 种）；composition 复合控件另立 4 段行；
        //   非开放 kind（set_cooldown_or_flag / foot_platform / air_jump / break_terrain / launch_projectile 裸块）
        //   只读「特殊机制块」行（D1 铁律：禁删禁改 kind，技能其他部分可编辑）；
        //   D1 表外额外键只读展示（写侧永不触碰）。
        // ============================================================================================

        private static void BuildPayloadMetaEditor(RectTransform content, SkillDefV3 def, int index)
        {
            if (content == null || def == null || def.Payloads == null || index < 0 || index >= def.Payloads.Count) return;

            // 批 C P4（必填禁保存）：本块「缺：X」提示行挂**本卡第一行**——块内缺必需参数会让整条技能编译失败、
            // 运行时静默消失，所以哪怕下面是只读的特殊机制块也要先说清楚「缺什么」（红点已在卡片上，点进来得能看到原因）。
            BuildRequiredHintRow(content, SkillForgeCardKind.Payload, index);

            // 批 C P3b（19 编辑器归位·保留 3 之一）：control_dr（控制递减）编辑器**原样搬进效果块卡**——
            // 它表达「本技施加控制后的递减阶梯」，与效果块同屏才有意义；7 行全部生效、语义一字未改
            //（读写单源仍是 SkillForgeEditing.SkillForgeControlDrEditor + SkillControlDrRules）。
            // 只在首块渲一次（多块不重复画同一组定义级字段）；特殊机制块提前 return 也要能看到它。
            if (index == 0) BuildControlDrEditor(content, def);

            string specialKind = ForgePanelLayerNav.SpecialPayloadBlockKind(def, index);
            if (specialKind != null)
            {
                BuildHintRow(content, "EffectSpecialBlock",
                    "特殊机制块（" + ForgePanelLayerNav.EffectBlockTitle(def, index) + "）："
                    + ForgePanelLayerMap.PayloadBlockSummary(def, index));
                BuildHintRow(content, "EffectSpecialBlockNote",
                    "该块种类与参数只读，且锁位禁移（块序=执行序）；技能其他部分照常可编辑。"
                    + "需要普通效果块时另加一块即可（本块保留原机制）。");
                return;
            }

            BuildEffectKindRow(content, def, index);

            ForgeVisibleContext ctx = ForgePanelLayerNav.BuildContext(def);
            List<ForgeFieldMeta> commonFields = ForgePanelLayerNav.FieldsOf(def, ForgeFieldMetaTable.LayerEffectCommon, ctx);
            for (int i = 0; i < commonFields.Count; i++)
            {
                if (string.Equals(commonFields[i].Field, "kind", StringComparison.Ordinal)) continue; // 专行（写侧带旧键清理）
                BuildMetaFieldRow(content, def, ForgeFieldMetaTable.LayerEffectCommon, commonFields[i], index);
            }

            string kindWire = SkillV2Enums.ToWire(def.Payloads[index].Kind);
            string effectLayer = ForgePanelLayerMap.LayerOfPayloadKind(kindWire);
            List<ForgeFieldMeta> fields = ForgePanelLayerNav.FieldsOf(def, effectLayer, ctx);
            for (int i = 0; i < fields.Count; i++)
            {
                if (fields[i].Control == ForgeControlKind.Composite
                    && string.Equals(fields[i].Field, "composition", StringComparison.Ordinal))
                {
                    BuildCompositionRow(content, def, index, effectLayer, fields[i]);
                    continue;
                }
                BuildMetaFieldRow(content, def, effectLayer, fields[i], index);
            }

            if (string.Equals(kindWire, "damage", StringComparison.Ordinal))
            {
                // 积分片 c·C4：主旋钮默认隐藏后，这句「与顶部技能伤害系数相乘」只在存量 legacy ≠1 时才成立。
                // 批 C P5：文案单源搬进 SkillForgeFieldCrossRef（与基础卡根层行那句互指成对，禁面板再写一份字面量）。
                float rootScale;
                bool legacyRoot = SkillParamSyntax.TryParseNumber(SkillForgeFieldAccess.GetValue(def, "dmg_scale"), out rootScale)
                                  && Math.Abs(rootScale - 1f) >= 1e-4f;
                BuildHintRow(content, "EffectDamageScaleAlias", SkillForgeFieldCrossRef.BlockDmgScale(legacyRoot));
            }
            // 积分片 c·C4：年份预览改挂块内 scale（damage / dot 两块才有「满档倍率」这个旋钮）。
            // 轻量三点摘要（1/5/9 环），不再摊 9 环全表；scale ≤ 0 / 读不到 ⇒ 不渲染（返回 null）。
            if (string.Equals(kindWire, "damage", StringComparison.Ordinal)
                || string.Equals(kindWire, "dot", StringComparison.Ordinal))
            {
                string scaleText;
                float blockScale;
                if (ForgePanelLayerMap.TryRead(def, effectLayer, "scale", index, out scaleText)
                    && SkillParamSyntax.TryParseNumber(scaleText, out blockScale))
                {
                    string ringSummary = SkillForgeYearPreviewRules.BuildRingScaleSummary(blockScale);
                    if (!string.IsNullOrEmpty(ringSummary))
                    {
                        BuildHintRow(content, "EffectScaleYearSummary", ringSummary);
                    }
                }
            }
            string summary = ForgePanelLayerNav.EffectBlockSummary(def, index);
            if (!string.IsNullOrEmpty(summary)) BuildHintRow(content, "EffectBlockSummary", summary);

            List<string> extraKeys = ForgePanelLayerMap.PayloadExtraKeys(def, index);
            if (extraKeys.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < extraKeys.Count; i++)
                {
                    if (i > 0) sb.Append('、');
                    sb.Append(extraKeys[i]);
                }
                BuildHintRow(content, "EffectExtraHint", "额外参数（保留中只读，面板不可改）：" + sb);
            }
        }

        /// <summary>效果块种类行（下拉；写侧走 SetPayloadKind —— 清旧 kind 封闭键 + 补新 kind 种子，与旧编辑器同源）。</summary>
        private static void BuildEffectKindRow(RectTransform content, SkillDefV3 def, int index)
        {
            ForgeFieldMeta kindMeta = null;
            List<ForgeFieldMeta> commons = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerEffectCommon);
            for (int i = 0; i < commons.Count; i++)
            {
                if (string.Equals(commons[i].Field, "kind", StringComparison.Ordinal)) kindMeta = commons[i];
            }
            if (kindMeta == null) return;

            string kindWire = SkillV2Enums.ToWire(def.Payloads[index].Kind);
            var row = NewRow(content, "EffectKindRow");
            row.Field = ForgeFieldMetaTable.LayerEffectCommon + "/kind";
            row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (row.Label != null) row.Label.text = "效果块 #" + (index + 1) + " 种类";
            row.Error = DdUiKit.NativeText(row.Root, "Error", new Vector2(406f, 4f), new Vector2(178f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (row.Error != null) row.Error.text = "";
            row.Button = ForgeTab(row.Root, "KindBtn", ForgePanelLayerNav.LabelOf(ForgeFieldMetaTable.LayerEffectCommon, "kind", kindWire),
                new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out row.ButtonLabel);
            if (row.Button != null)
            {
                row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                DdUiKit.AttachDropdownCaret(row.Button);
                int idx = index;
                var options = new List<string>();
                for (int i = 0; i < kindMeta.EnumValues.Length; i++) options.Add(kindMeta.EnumValues[i].Wire);
                row.Button.onClick.AddListener(delegate
                {
                    string cur = SkillV2Enums.ToWire(def.Payloads[idx].Kind);
                    OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), row.ButtonLabel, options, cur,
                        wire => ForgePanelLayerNav.LabelOf(ForgeFieldMetaTable.LayerEffectCommon, "kind", wire),
                        wire =>
                        {
                            SkillPayloadKind k;
                            IList<string> removed;
                            if (!SkillV2Enums.TryParsePayloadKind(wire, out k)
                                || !SkillForgeEditing.SetPayloadKind(def, idx, k, out removed))
                            {
                                SetRowError(row, "该种类不可用");
                                return;
                            }
                            s_compositionRowState.Clear(); // 增删段批：换种类后拆散面板整抠重建 ⇒ 空行记忆整体清
                            AfterEdit(def, null);
                            RebuildLint();
                            string lintText = s_lintText != null ? s_lintText.text : "";
                            RebuildCardFlow();
                            string notice = SkillForgeEditing.RemovedPayloadKeysNotice(removed);
                            if (notice.Length > 0 && s_lintText != null)
                            {
                                SetLintText(SkillForgeEditing.MergeLintAndNotice(lintText, notice));
                            }
                            RebuildParamPanel(); // 参数面整层换（按新 kind 重新出字段）
                        },
                        SkillForgeZeroExampleRules.PayloadKindField);
                });
            }
            s_payloadKindBtns.Add(row.Button); // dd_uiprobe 族载体（forge.payload{i}.kind；与旧编辑器同一时刻只展开一个）
            if (row.Button != null) s_metaRowBtns.Add(row.Button); // dd_uiprobe 族（forge.metarow）
            s_controlRows.Add(row);
        }

        /// <summary>
        /// composition 复合控件（F11 第二改：类型下拉 + 百分比输入；规格 §12.3）：开关 + 可增删段（已用段数起，1~4 行）+ 合计行。
        /// 增删段（2026-12-18 尘需求）：「＋ 加一段」多显示一行空段、「－ 删一段」删最后一行（到上限/下限置灰）；
        /// 空行不在 raw 里 ⇒ 行数记面板会话记忆 s_compositionRowState（切定义/块增删移即清）。
        /// 存储文法不变（type@ratio 0~1 小数；ComposeComposition 单源）；百分比只是 UI 显示/输入单位。
        /// 越界/非数字 ⇒ 不写盘 + 回弹 + 行内红字（Core 规则单源 ForgePanelLayerNav 校验）；
        /// 两空 = 空槽（删段）；合计≠100% 红字 + 保存拦截（OnSaveAs/OnSaveToLibrary 双闸）。
        /// </summary>
        private static void BuildCompositionRow(RectTransform content, SkillDefV3 def, int index, string layer, ForgeFieldMeta meta)
        {
            string current;
            if (!ForgePanelLayerMap.TryRead(def, layer, meta.Field, index, out current)) current = "";
            string raw = current ?? "";
            string stateKey = CompositionRowStateKey(def, index, layer, meta.Field);

            var head = NewRow(content, "CompositionToggle");
            head.Label = DdUiKit.NativeText(head.Root, "Label", new Vector2(4f, 4f), new Vector2(150f, 18f),
                11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
            if (head.Label != null) head.Label.text = meta.Label;
            bool on = !string.IsNullOrEmpty(raw);
            head.Button = ForgeTab(head.Root, "Btn", on ? "开" : "关",
                new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out head.ButtonLabel);
            if (head.Button != null)
            {
                head.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                head.Button.onClick.AddListener(delegate
                {
                    // 增删段批：开/关都是新一盘 ⇒ 行数记忆一并忘掉（关掉后再开回到 1 行种子）
                    s_compositionRowState.Forget(stateKey);
                    // 关 → 清空（回到单段旧口径）；开 → 写一段 100% 种子（可见可改，不藏值）
                    string next = on ? "" : "slash@1";
                    if (!ForgePanelLayerMap.TryWrite(def, layer, meta.Field, index, next))
                    {
                        SetRowError(head, "当前组合下不可写");
                        return;
                    }
                    AfterEdit(def, null);
                    RebuildLint();
                    RebuildCardFlow();
                    RebuildParamPanel();
                });
            }
            if (head.Button != null) s_metaRowBtns.Add(head.Button); // dd_uiprobe 族（forge.metarow）
            s_controlRows.Add(head);

            if (!on)
            {
                BuildHintRow(content, "CompositionOffHint", "关闭 = 整块单一伤害（旧口径）；打开后可逐段选伤害类型并填百分比（合计须 100%）");
                return;
            }

            // 类型下拉选项单源 = ForgeFieldMetaTable.DamageTypeOptions()（11 种，含 chop/damage）；
            // 首项空哨兵 ""（显示「（空）」）= 清该段类型，配空百分比把该槽变回空槽（删段）。
            ForgeEnumOption[] typeOptions = ForgeFieldMetaTable.DamageTypeOptions();
            var typeWires = new List<string>(typeOptions.Length + 1);
            typeWires.Add("");
            for (int ti = 0; ti < typeOptions.Length; ti++) typeWires.Add(typeOptions[ti].Wire);

            // 增删段（2026-12-18 尘需求）：显示行数 = 已用非空段数（至少 1 行）＋玩家点「＋ 加一段」多出的空行，
            // 上限仍 CompositionMaxSegments（4）。空行不在 raw 里 ⇒ 行数记在面板会话记忆（s_compositionRowState）。
            List<string> segments = ForgePanelLayerNav.CompositionSegments(raw);
            int displayRows = ForgePanelLayerNav.CompositionDisplayRowCount(raw, s_compositionRowState.RequestedRows(stateKey));
            for (int slot = 0; slot < displayRows; slot++)
            {
                int captured = slot;
                string value = segments[captured];
                string segType;
                string segRatio;
                ForgePanelLayerNav.TrySplitCompositionSegment(value, out segType, out segRatio);
                if (string.IsNullOrEmpty(segType)) segType = "";
                if (string.IsNullOrEmpty(segRatio)) segRatio = "";
                string typeNow = segType.ToLowerInvariant();
                string pctNow = segRatio.Length == 0 ? "" : ForgePanelLayerNav.CompositionPercentText(segRatio);

                var row = NewRow(content, "CompositionSeg" + captured);
                row.Label = DdUiKit.NativeText(row.Root, "Label", new Vector2(4f, 4f), new Vector2(44f, 18f),
                    11, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft, false);
                if (row.Label != null) row.Label.text = "第" + (captured + 1) + "段";

                TMP_Text typeLabel = null;
                row.Button = ForgeTab(row.Root, "Type", CompositionTypeLabel(typeOptions, typeNow),
                    new Vector2(50f, 2f), new Vector2(128f, 22f), 10, out typeLabel);
                if (row.Button != null)
                {
                    row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                    DdUiKit.AttachDropdownCaret(row.Button);
                    row.Button.onClick.AddListener(delegate
                    {
                        OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), typeLabel, typeWires, typeNow,
                            wire => CompositionTypeLabel(typeOptions, wire),
                            wire =>
                            {
                                typeNow = wire ?? "";
                                string built;
                                string err;
                                if (!ForgePanelLayerNav.TryBuildCompositionSegment(typeNow, pctNow, out built, out err))
                                {
                                    // 空白行交互（增删段批）：只差百分比时保住已选类型（按钮显已选中文名）+ 明确红字，等百分比补齐再写盘
                                    if (typeLabel != null) typeLabel.text = CompositionTypeLabel(typeOptions, typeNow);
                                    if (typeNow.Length > 0 && pctNow.Length == 0)
                                    {
                                        SetRowError(row, "请填写百分比（0~100）");
                                        return;
                                    }
                                    SetRowError(row, err ?? "比例非法");
                                    return;
                                }
                                List<string> parts = ForgePanelLayerNav.CompositionSegments(raw);
                                parts[captured] = built;
                                string composed = ForgePanelLayerNav.ComposeComposition(parts);
                                if (!ForgePanelLayerMap.TryWrite(def, layer, meta.Field, index, composed))
                                {
                                    SetRowError(row, "composition 写不进去（该块不可写）");
                                    return;
                                }
                                AfterEdit(def, null);
                                RebuildLint();
                                RebuildParamPanel();
                            });
                    });
                }

                row.Input = BuildRawInput(row.Root, "Input", 182f, 86f, pctNow, "0~100");
                if (row.Input != null)
                {
                    row.Input.onEndEdit.AddListener(delegate
                    {
                        string entered = row.Input.text == null ? "" : row.Input.text.Trim();
                        string built;
                        string err;
                        if (!ForgePanelLayerNav.TryBuildCompositionSegment(typeNow, entered, out built, out err))
                        {
                            // 空白行交互（增删段批）：百分比本身合法、只差类型 ⇒ 保住已填的百分比 + 红字，等选类型再写盘
                            string ratioOnly;
                            string pctErr;
                            if (typeNow.Length == 0
                                && ForgePanelLayerNav.TryCompositionRatioFromPercent(entered, out ratioOnly, out pctErr))
                            {
                                pctNow = entered;
                                SetRowError(row, "请选择伤害类型");
                                return;
                            }
                            row.Input.text = pctNow;
                            SetRowError(row, err ?? "比例非法");
                            return;
                        }
                        List<string> parts = ForgePanelLayerNav.CompositionSegments(raw);
                        parts[captured] = built;
                        string composed = ForgePanelLayerNav.ComposeComposition(parts);
                        if (string.Equals(composed, raw, StringComparison.Ordinal))
                        {
                            SetRowError(row, "");
                            return;
                        }
                        if (!ForgePanelLayerMap.TryWrite(def, layer, meta.Field, index, composed))
                        {
                            row.Input.text = pctNow;
                            SetRowError(row, "composition 写不进去（该块不可写）");
                            return;
                        }
                        AfterEdit(def, null);
                        RebuildLint();
                        RebuildParamPanel();
                    });
                }

                // % 后缀小修（2026-12-18 尘要求「后面加个百分比就行了」）：纯显示后缀，紧贴百分比输入框右侧
                // （输入框 x=182 w=86 ⇒ 右缘 268）；**不改输入语义**（输入仍是 0~100 数字，不带 %）。
                // Error 起点右移（272→286、宽 292→278）避开后缀，末端仍对齐行内 564。
                var pctSuffix = DdUiKit.NativeText(row.Root, "PercentSuffix", new Vector2(270f, 4f), new Vector2(12f, 18f),
                    11, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft, false);
                if (pctSuffix != null) pctSuffix.text = "%";
                row.Error = DdUiKit.NativeText(row.Root, "Error", new Vector2(286f, 4f), new Vector2(278f, 18f),
                    10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
                if (row.Error != null) row.Error.text = "";
                s_controlRows.Add(row);
            }

            // 增/删段按钮（2026-12-18 尘需求：不能再要求玩家自己把某段抹空才能变相删段）
            //   加一段 = 多显示一行空段（到 4 行置灰）；删一段 = 删最后一行
            //   （末行有内容 ⇒ 经 ComposeComposition 重写 raw；末行是空行 ⇒ raw 不动，直接收掉行）。只剩 1 行时置灰。
            bool canAddSeg = ForgePanelLayerNav.CanAddCompositionSegment(displayRows);
            bool canRemoveSeg = ForgePanelLayerNav.CanRemoveCompositionSegment(displayRows);
            var segBtnRow = NewRow(content, "CompositionSegButtons");
            segBtnRow.Error = DdUiKit.NativeText(segBtnRow.Root, "Error", new Vector2(192f, 4f), new Vector2(360f, 18f),
                10, DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (segBtnRow.Error != null) segBtnRow.Error.text = "";
            var addSegBtn = ForgeTab(segBtnRow.Root, "AddSeg", "＋ 加一段",
                new Vector2(4f, 2f), new Vector2(88f, 22f), 10, out TMP_Text _);
            if (addSegBtn != null)
            {
                addSegBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                if (!canAddSeg)
                {
                    addSegBtn.interactable = false;
                }
                addSegBtn.onClick.AddListener(delegate
                {
                    int nextRows;
                    if (!ForgePanelLayerNav.TryAddCompositionSegment(displayRows, out nextRows)) return;
                    s_compositionRowState.SetRequestedRows(stateKey, nextRows);
                    RebuildParamPanel();
                });
            }
            var removeSegBtn = ForgeTab(segBtnRow.Root, "RemoveSeg", "－ 删一段",
                new Vector2(96f, 2f), new Vector2(88f, 22f), 10, out TMP_Text _);
            if (removeSegBtn != null)
            {
                removeSegBtn.navigation = new Navigation { mode = Navigation.Mode.None };
                if (!canRemoveSeg)
                {
                    removeSegBtn.interactable = false;
                }
                removeSegBtn.onClick.AddListener(delegate
                {
                    string newRaw;
                    int newRows;
                    if (!ForgePanelLayerNav.TryRemoveLastCompositionSegment(raw, displayRows, out newRaw, out newRows)) return;
                    s_compositionRowState.SetRequestedRows(stateKey, newRows);
                    if (!string.Equals(newRaw, raw, StringComparison.Ordinal))
                    {
                        if (!ForgePanelLayerMap.TryWrite(def, layer, meta.Field, index, newRaw))
                        {
                            SetRowError(segBtnRow, "composition 写不进去（该块不可写）");
                            return;
                        }
                        AfterEdit(def, null);
                        RebuildLint();
                        RebuildCardFlow();
                    }
                    RebuildParamPanel();
                });
            }
            s_controlRows.Add(segBtnRow);

            string sumText = ForgePanelLayerNav.CompositionSumText(raw);
            bool sumOk = ForgePanelLayerNav.CompositionSumOk(raw);
            var sumRow = NewRow(content, "CompositionSum");
            sumRow.Error = DdUiKit.NativeText(sumRow.Root, "Error", new Vector2(4f, 4f), new Vector2(560f, 18f),
                10, sumOk ? DdUiKit.NativePalette.Good : DdUiKit.NativePalette.WarnText, TextAnchor.MiddleLeft, false);
            if (sumRow.Error != null)
            {
                sumRow.Error.color = sumOk ? DdUiKit.NativePalette.Good : DdUiKit.NativePalette.WarnText;
                sumRow.Error.text = sumText;
            }
            s_controlRows.Add(sumRow);
        }

        /// <summary>
        /// composition 分段行显示记忆的 key：定义实例 + 块下标 + 层 + 字段。
        /// 带定义对象身份（RuntimeHelpers.GetHashCode）⇒ 换定义/导入/复制后不命中，脏行数不串到别的定义；
        /// 同一块内下标+层+字段唯一；块增删移/换种类时面板另行 Clear（防下标复用串到新块）。
        /// </summary>
        private static string CompositionRowStateKey(SkillDefV3 def, int index, string layer, string field)
        {
            int defId = def != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(def) : 0;
            return defId + "|" + index + "|" + (layer ?? "") + "|" + (field ?? "");
        }

        /// <summary>伤害类型 wire → 下拉显示名（单选源 ForgeFieldMetaTable.DamageTypeOptions；空 wire = 空哨兵）。</summary>
        private static string CompositionTypeLabel(ForgeEnumOption[] options, string wire)
        {
            if (string.IsNullOrEmpty(wire)) return "（空）";
            if (options != null)
            {
                for (int i = 0; i < options.Length; i++)
                {
                    if (string.Equals(options[i].Wire, wire, StringComparison.Ordinal))
                        return options[i].Label + "（" + options[i].Wire + "）";
                }
            }
            return wire;
        }

        /// <summary>
        /// projectile 造型两行（D-2，片 5b-2）：类别行 = meta 3 值下拉；造型行 = ForgeShapeCatalog 按类别过滤的目录下拉。
        /// 两行都写成对键（<see cref="ForgePanelLayerMap.TryWriteCompositeProjectileShape"/> 单源）；
        /// 切类别时旧 wire 不属于新类别 ⇒ 取新类别目录首项（防写下运行期认不出的键对）。
        /// </summary>
        private static void BuildProjectileShapeRow(ControlRow row, SkillDefV3 def, string layer, ForgeFieldMeta meta)
        {
            string shapeKind;
            string shapeWire;
            ForgePanelLayerMap.TryReadProjectileShapeParts(def, out shapeKind, out shapeWire);
            if (string.IsNullOrEmpty(shapeKind)) shapeKind = ForgeShapeCatalog.KindCrescent;

            if (string.Equals(meta.Field, "shape_kind", StringComparison.Ordinal))
            {
                var options = new List<string>();
                for (int i = 0; i < meta.EnumValues.Length; i++) options.Add(meta.EnumValues[i].Wire);
                string shown = ForgePanelLayerNav.LabelOf(layer, meta.Field, shapeKind);
                row.Button = ForgeTab(row.Root, "ShapeKind", shown,
                    new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out row.ButtonLabel);
                if (row.Button == null) return;
                row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
                DdUiKit.AttachDropdownCaret(row.Button);
                row.Button.onClick.AddListener(delegate
                {
                    OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), row.ButtonLabel, options, shapeKind,
                        wire => ForgePanelLayerNav.LabelOf(layer, meta.Field, wire),
                        wire =>
                        {
                            if (!ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape_kind", wire))
                            {
                                SetRowError(row, "造型类别不可写");
                                return;
                            }
                            SetRowError(row, "");
                            AfterEdit(def, null);
                            RebuildLint();
                            RebuildCardFlow();
                            RebuildParamPanel(); // 造型目录随类别换
                        });
                });
                return;
            }

            if (string.Equals(shapeKind, ForgeShapeCatalog.KindCrescent, StringComparison.Ordinal))
            {
                // 诚实只读：v3 没有月牙几何键（缺键缺省 = 月牙·横）⇒ 不给点了就写不进去的假下拉
                var crescentBtn = ForgeTab(row.Root, "Shape", "月牙·横（默认；v3 无独立几何键）",
                    new Vector2(158f, 2f), new Vector2(242f, 22f), 10, out TMP_Text _);
                if (crescentBtn != null) crescentBtn.interactable = false;
                return;
            }
            IReadOnlyList<ForgeShapeEntry> entries = ForgeShapeCatalog.OfKind(shapeKind);
            if (entries.Count == 0)
            {
                var emptyBtn = ForgeTab(row.Root, "Shape", "该类别无造型",
                    new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out TMP_Text _);
                if (emptyBtn != null) emptyBtn.interactable = false;
                return;
            }
            var wires = new List<string>();
            for (int i = 0; i < entries.Count; i++) wires.Add(entries[i].Wire);
            string currentWire = string.IsNullOrEmpty(shapeWire) ? wires[0] : shapeWire;
            row.Button = ForgeTab(row.Root, "Shape", ShapeEntryLabel(shapeKind, currentWire),
                new Vector2(158f, 2f), new Vector2(242f, 22f), 11, out row.ButtonLabel);
            if (row.Button == null) return;
            row.Button.navigation = new Navigation { mode = Navigation.Mode.None };
            DdUiKit.AttachDropdownCaret(row.Button);
            row.Button.onClick.AddListener(delegate
            {
                OpenEnumDropdown(row.Button.GetComponent<RectTransform>(), row.ButtonLabel, wires, currentWire,
                    wire => ShapeEntryLabel(shapeKind, wire),
                    wire =>
                    {
                        if (!ForgePanelLayerMap.TryWriteCompositeProjectileShape(def, "shape", wire))
                        {
                            SetRowError(row, "该造型不可写（不在当前类别目录）");
                            return;
                        }
                        SetRowError(row, "");
                        AfterEdit(def, null);
                        RebuildLint();
                        RebuildCardFlow();
                        RebuildParamPanel();
                    });
            });
        }

        /// <summary>造型 wire → 中文名（目录单源；查不到回退 wire）。</summary>
        private static string ShapeEntryLabel(string shapeKind, string wire)
        {
            IReadOnlyList<ForgeShapeEntry> entries = ForgeShapeCatalog.OfKind(shapeKind);
            for (int i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].Wire, wire, StringComparison.Ordinal)) return entries[i].Label;
            }
            return wire ?? "";
        }

        /// <summary>顶部主动/被动分流（common.type）：切技能类型（不做任何数据迁移，只改 type）。</summary>
        /// <summary>meta 行中文名（含单位）。</summary>
        private static string MetaFieldLabel(ForgeFieldMeta meta)
        {
            if (meta == null) return "";
            return string.IsNullOrEmpty(meta.Unit) ? meta.Label : meta.Label + "（" + meta.Unit + "）";
        }

        /// <summary>meta 行输入框占位提示（范围当人话）。</summary>
        private static string MetaRangeHint(ForgeFieldMeta meta)
        {
            if (meta == null) return null;
            bool hasMin = meta.Min.HasValue;
            bool hasMax = meta.Max.HasValue;
            if (!hasMin && !hasMax) return string.IsNullOrEmpty(meta.Unit) ? "值" : meta.Unit;
            string range = (hasMin ? ForgePanelLayerNav.FormatNumber(meta.Min.Value) : "不限")
                           + "~" + (hasMax ? ForgePanelLayerNav.FormatNumber(meta.Max.Value) : "不限");
            return string.IsNullOrEmpty(meta.Unit) ? range : range + " " + meta.Unit;
        }

        // ============================================================================================
        // 显示文案 / 着色
        // ============================================================================================

        private static string KindLabel(SkillForgeCardKind kind)
        {
            switch (kind)
            {
                case SkillForgeCardKind.Targeting: return "目标";
                case SkillForgeCardKind.Trigger: return "触发";
                case SkillForgeCardKind.Delivery: return "投送";
                case SkillForgeCardKind.Payload: return "效果块";
                case SkillForgeCardKind.Handler: return SkillForgeFieldLabels.SpecialHandlerConcept();
                case SkillForgeCardKind.Phase: return "相位";
                case SkillForgeCardKind.Passive: return "被动";
                default: return "";
            }
        }

        private static Color KindColor(SkillForgeCardKind kind)
        {
            switch (kind)
            {
                case SkillForgeCardKind.Targeting: return DdUiKit.NativePalette.FrameHi;
                case SkillForgeCardKind.Trigger: return DdUiKit.NativePalette.Gold;
                case SkillForgeCardKind.Delivery: return DdUiKit.NativePalette.Accent;
                case SkillForgeCardKind.Payload: return DdUiKit.NativePalette.Num;
                case SkillForgeCardKind.Handler: return DdUiKit.NativePalette.Gold;
                case SkillForgeCardKind.Phase: return DdUiKit.NativePalette.Dim;
                case SkillForgeCardKind.Passive: return DdUiKit.NativePalette.Label;
                default: return DdUiKit.NativePalette.Dim;
            }
        }

        // ---------- dd_uiprobe 元素级只读探针（B4；纯读取，绝不触发回调、绝不改状态） ----------
        // 置于类尾：新增成员不移动本文件既有 file:line 锚（规格/文档大量按行号引用）。

        /// <summary>入口按钮引用（BuildEntry 建/重建时更新；字段引用契约的载体，供 dd_uiprobe 读当前活实例）。</summary>
        private static Button s_entryBtn;

        /// <summary>dd_uiprobe 元素访问器：charsheet.entry.forge（魂技工坊入口 / 节点 SkillForgeEntry，规格 §2.5 B 区）。
        /// 未知 key 返回 null；未建即字段真 null；返回**原始字段引用**（被销毁时保留伪 null，不归一，规格 §2.3/§4.2）。
        /// 纯读取：绝不触发回调、绝不 SetActive、绝不改 interactable、不扫树/不反射/不缓存。</summary>
        /// 波 2（W2-C1a）：+86 个 skillforge 固定键（规格 §2.4-1，逐字 case）；每键只 return 类尾载体块原始字段引用（伪 null 保留、零归一/零缓存/零写/零反射/零扫树）。
        public static Button ProbeElement(string key)
        {
            // 波 2（W2-C1b）：索引族键先走 Core 单一解析源 UiProbeCatalog.TryParseElementKey（宿主零 substring、零 split、
            // 零自研数字切分）；解析成功且为索引形 ⇒ 42 族分派（§2.4-2，全部 0 基，与族容器下标同基）。
            // W2-D 把 42 族登记进目录前，Core 对族键恒返回 false ⇒ 不命中、落回下方固定键 switch（§9「D 验收在 C 之后」
            // 的必然中间态，非缺陷；已在目录的 charsheet.entry.forge 解析为「非索引形」⇒ 同样落到下方 switch，零影响）。
            string family;
            int index;
            bool indexed;
            if (UiProbeCatalog.TryParseElementKey(key, out family, out index, out indexed) && indexed)
            {
                switch (family)
                {
                    case "forge.cat": return ProbeFamilyButtonAt(s_categoryBtns, index);
                    case "forge.template": return ProbeTemplateButtonAt(index);
                    case "forge.card.select": return ProbeFamilyButtonAt(s_cardSelectBtns, index);
                    case "forge.card.remove": return ProbeFamilyButtonAt(s_cardRemoveBtns, index);
                    case "forge.card.movel": return ProbeFamilyButtonAt(s_cardMoveLeftBtns, index);
                    case "forge.card.mover": return ProbeFamilyButtonAt(s_cardMoveRightBtns, index);
                    case "forge.ctlcycle": return ProbeControlRowButtonAt(SkillDefControlKind.Toggle, index);
                    case "forge.ctlselect": return ProbeControlRowButtonAt(SkillDefControlKind.Select, index);
                    case "forge.dropdown.option": return ProbeFamilyButtonAt(s_dropdownOptionBtns, index);
                    case "forge.payload.kind": return ProbeFamilyButtonAt(s_payloadKindBtns, index);
                    case "forge.metarow": return ProbeFamilyButtonAt(s_metaRowBtns, index);
                    // 批 C P3c（撤专家 raw）：forge.payload.param / forge.dict / forge.hybrid 三族（含 .del 变体）
                    // 随宿主编辑器删除而退役——访问器分支、族容器、计数分支、复位调用四处同批摘除。
                    case "forge.phase": return ProbeFamilyButtonAt(s_phaseBtns, index);
                    case "forge.phase.del": return ProbeFamilyButtonAt(s_phaseDelBtns, index);
                    default: return null; // 已解析成「族 + 索引」却不属本面板：不猜、不兜底
                }
            }
            switch (key)
            {
                case "charsheet.entry.forge": return s_entryBtn; // 波 1（B4）既有键
                case "forge.backdrop": return s_backdropBtn;
                case "forge.close": return s_closeBtn;
                case "forge.trial": return s_trialBtn;
                case "forge.saveas": return s_saveAsBtn;
                case "forge.copycustom": return s_copyCustomBtn;   // 片 2′：复制为自定义
                case "forge.save": return s_saveBtn;
                case "forge.undo": return s_undoBtn;
                case "forge.redo": return s_redoBtn;
                case "forge.clear": return s_clearBtn;
                case "forge.addpayload": return s_addPayloadBtn;
                case "forge.page.prev": return s_pagePrevBtn;
                case "forge.page.next": return s_pageNextBtn;
                case "forge.library.reject": return s_libraryRejectBtn; // R-s2 s2e：拒收门红字行
                case "forge.descauto": return s_descAutoBtn;
                case "forge.share.export": return s_shareExportBtn;
                case "forge.share.import": return s_shareImportBtn;
                case "forge.clearconfirm.yes": return s_clearYesBtn;
                case "forge.clearconfirm.no": return s_clearNoBtn;
                case "forge.dropdown.backdrop": return s_dropdownBackdropBtn;
                // D-19 阶段1 诊断探针：当前在册的下拉触发器（展开时写入、收起清 null）⇒ 返回其 Button 本体；
                // null/已销毁统一走 Unity 重载 ==（伪 null 归 null，探针按 absent 处理）。
                case "forge.dropdown.trigger": return s_dropdownTrigger != null ? s_dropdownTrigger.GetComponent<Button>() : null;
                case "forge.share.backdrop": return s_shareBackdropBtn;
                case "forge.share.close": return s_shareCloseBtn;
                case "forge.share.write": return s_shareWriteBtn;
                case "forge.share.copy": return s_shareCopyBtn;
                case "forge.share.paste": return s_sharePasteBtn;
                case "forge.share.importcode": return s_shareImportGoBtn;
                case "forge.pick.anim_spec": return s_pickAnimBtn;
                case "forge.pick.sound_key": return s_pickSoundBtn;
                case "forge.animloop.toggle": return s_animLoopToggleBtn;
                // 批 C P3c（撤专家 raw）：forge.add.payload.{key,value,add} / forge.add.dict.{key,value,add}
                // 与 forge.payloadscale.kind 七个锚随旧字典编辑器整簇退役（载体方法已删 ⇒ 目录条目同批摘，
                // 目录↔访问器双向对账锁会在这里逼出残留）。
                // 批 C P1（2026-12-11）：forge.phase.add 载体随死代码编辑器 BuildPhaseHooksEditor 一并退役
                // （目录条目片 4a 已摘，开关分支成了指向空字段的死引用 ⇒ 删字段即编译不通，所以这里同批删）。
                // 批 C P3b 重指：channel 编辑器撤（退 3 重复）⇒ move_policy 行归触发卡（channel_hold 视图）。
                case "forge.channel.move": return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, "move_policy");
                case "forge.channel.release": return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, "release_mode");
                // 批 C P3b 重指：empower 编辑器撤（退 3 重复）⇒ 开关即「触发方式 = 攻击时附带」。
                case "forge.empower.on": return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, "kind");
                case "forge.empower.type": return ProbeCardRowButton(ForgeFieldMetaTable.LayerTrigger, "window_type");
                case "forge.controldr.on": return s_controlDrOnBtn;
                // 批 C P3b 重指：finisher_window 编辑器撤（退 3 重复）⇒ 处决开关即效果块伤害的「即死」行。
                case "forge.finisher.on": return ProbeCardRowButton(ForgeFieldMetaTable.LayerEffectDamage, "execute");
                // 批 C P3b 重指：toggle 编辑器撤（保留 3 归卡）⇒ 开关技行在投送卡 zone 子层（写官方 toggle_origin）。
                case "forge.toggle.on": return ProbeCardRowButton(ForgeFieldMetaTable.LayerDeliveryZone, "toggle_origin");
                case "forge.animloop.fullpreview": return s_animLoopArea != null && s_animLoopArea.FullPreviewBtn != null ? s_animLoopArea.FullPreviewBtn : null;
                case "forge.animloop.clearseg": return s_animLoopArea != null && s_animLoopArea.ClearSegBtn != null ? s_animLoopArea.ClearSegBtn : null;
                default: return null;
            }
        }

        // ---------- D-19 阶段1 · 下拉开关事件诊断（纯诊断：计数器只被 dd_dropdowndiag 读取，零生产判定消费） ----------
        // 目的：一次点击内 CloseDropdown / OpenEnumDropdown 各被调了几次、末次帧号，用于端内区分
        // 「backdrop 先关 + 同一次点击的触发器再开」（double-event）与「触发器实例被替换」（instance-change）。
        // 纪律：四个计数器只在两个方法入口自增、只在 ReadAndResetDropdownDiag 读后清零；
        // 禁参与 guard / 关闭 / 重开任何判定（锁见 tests/FixBatch2UiSmallLockTests.cs 的 D-04 例内 D-19 段）。

        private static int s_dropdownCloseCalls;
        private static int s_dropdownOpenCalls;
        private static int s_dropdownLastCloseFrame = -1;
        private static int s_dropdownLastOpenFrame = -1;
        // 亚帧调用序：单调递增不复位（跨两次读取仍可比先后）；CloseSeq/OpenSeq 每次读取后置 -1（-1 = 本窗无事件）。
        private static int s_dropdownEventSeq;
        private static int s_dropdownCloseSeq = -1;
        private static int s_dropdownOpenSeq = -1;

        /// <summary>dd_dropdowndiag 快照（一次性取值；trigger 为 null/已销毁 ⇒ TriggerInstanceId = -1）。</summary>
        public struct DropdownDiagSnapshot
        {
            public int TriggerInstanceId;
            public bool TriggerAlive;
            public bool OverlayActiveSelf;
            public bool OverlayActiveInHierarchy;
            public bool BackdropActiveInHierarchy;
            public int CloseCalls;
            public int OpenCalls;
            public int LastCloseFrame;
            public int LastOpenFrame;
            public int CloseSeq;
            public int OpenSeq;
            public int NowFrame;
        }

        /// <summary>dd_dropdowndiag 唯一读取点：取只读快照并清零计数（诊断专用；禁任何生产判定读本方法或四个计数器）。</summary>
        public static DropdownDiagSnapshot ReadAndResetDropdownDiag()
        {
            var diag = new DropdownDiagSnapshot();
            diag.TriggerAlive = s_dropdownTrigger != null;   // Unity 重载 ==：已销毁对象按 null 处理
            diag.TriggerInstanceId = diag.TriggerAlive ? s_dropdownTrigger.GetInstanceID() : -1;
            diag.OverlayActiveSelf = s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeSelf;
            diag.OverlayActiveInHierarchy = s_dropdownOverlay != null && s_dropdownOverlay.gameObject.activeInHierarchy;
            diag.BackdropActiveInHierarchy = s_dropdownBackdropBtn != null && s_dropdownBackdropBtn.gameObject.activeInHierarchy;
            diag.CloseCalls = s_dropdownCloseCalls;
            diag.OpenCalls = s_dropdownOpenCalls;
            diag.LastCloseFrame = s_dropdownLastCloseFrame;
            diag.LastOpenFrame = s_dropdownLastOpenFrame;
            diag.CloseSeq = s_dropdownCloseSeq;
            diag.OpenSeq = s_dropdownOpenSeq;
            diag.NowFrame = Time.frameCount;
            s_dropdownCloseCalls = 0;
            s_dropdownOpenCalls = 0;
            s_dropdownLastCloseFrame = -1;
            s_dropdownLastOpenFrame = -1;
            s_dropdownCloseSeq = -1;
            s_dropdownOpenSeq = -1;
            return diag;
        }

        // ---------- dd_uiprobe 桥 B4/B5（波 2）：分类/档位页签选中态真源（只读，零缓存、零写） ----------

        /// <summary>dd_uiprobe 真源：forge.cat{i} 分类页签选中态（转调产品侧私有一元谓词 IsCategorySelected，禁第二份筛选状态）。
        /// s_workbench 未建 ⇒ false；只读、零缓存、零写。</summary>
        public static bool ProbeCategorySelected(int index)
        {
            return s_workbench != null && IsCategorySelected(index);
        }

        // ---------- dd_uiprobe 证据访问器 E1/E2/E3（波 2 规格 §3.1b）：一行只读，全部转调现有私有真源 ----------
        // 禁第二份状态：三者只把已有的私有字段/谓词暴露为只读属性，零缓存、零写、零副作用。

        /// <summary>dd_uiprobe 真源 E1：试播入口可见态（转调 TrialCastVisible，判定单源 SkillForgeTrial.IsEntryVisible）。</summary>
        public static bool ProbeTrialEntryVisible { get { return TrialCastVisible; } }

        /// <summary>dd_uiprobe 真源 E2：清空确认遮罩是否打开（转调 s_confirmOverlay；OnClearCards 开、关面板复位）。</summary>
        public static bool ProbeClearConfirmOverlayActive
        {
            get { return s_confirmOverlay != null && s_confirmOverlay.gameObject.activeSelf; }
        }

        /// <summary>dd_uiprobe 真源 E3：分享码弹窗是否打开（转调 s_shareOverlay；开/关同一份字段）。</summary>
        public static bool ProbeShareOverlayActive
        {
            get { return s_shareOverlay != null && s_shareOverlay.gameObject.activeSelf; }
        }

        // ---------- dd_uiprobe 区段「确实未启用」判定（批 C P3b：19 编辑器归位后的卡谓词版） ----------
        // 真源一律取本类现有状态与 Core 公开谓词（s_workbench.EditorDefinition / s_selectedCard /
        // s_selectedPayloadIndex / s_animLoopExpanded / ForgePanelLayerNav.FieldsOf（VisibleWhen 单源）/
        // AnimLoopEditorRules.IsChanneled / PresentationResourceCatalog.FirstUnknownCastTrigger / SkillActionParser），
        // 禁第二份状态、禁新缓存。
        // **批 C P3b 口径（56 锚处置）**：19 编辑器的 56 个区段锚按三档处置——
        //   ① 36 锚随 13 假功能退役：目录条目摘除 + 本 switch 的 case 一并摘除 + WiringLock retiredSections 白名单；
        //   ② 20 锚改判到**卡谓词**：谓词 =「该卡正在展开」&&「语义条件成立」（纯 def 函数，不看行是否存在，
        //      否则等于「恒假 ⇒ 一切缺失都合法」的假绿）；
        //   ③ animloop / animloop.area 连带改判到**基础卡演出组**视图（原依赖顶层 anim_spec 行，撤顶层后必假）。
        // 未登记区段一律返 false（= 视为启用）⇒ 缺失落 absent_not_built「真异常」口径，禁对 G 开黑洞。

        /// <summary>dd_uiprobe 真源：s_selectedPayloadIndex 在 def.Payloads 范围内。</summary>
        private static bool ProbePayloadIndexValid
        {
            get
            {
                if (s_workbench == null) return false;
                var def = s_workbench.EditorDefinition;
                return def != null && def.Payloads != null
                    && s_selectedPayloadIndex >= 0 && s_selectedPayloadIndex < def.Payloads.Count;
            }
        }

        /// <summary>dd_uiprobe 真源：某张片对应的参数组正在展开（ParamGroupOf 单源分派）。</summary>
        private static bool ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup group)
        {
            if (s_workbench == null || s_workbench.EditorDefinition == null || !s_selectedCard.HasValue) return false;
            return SkillForgeEditing.ParamGroupOf(s_selectedCard.Value) == group;
        }

        /// <summary>dd_uiprobe 真源：payload 编辑器已建（选中 Payload 卡 + 下标有效）。</summary>
        private static bool ProbePayloadSectionOpen
        {
            get { return ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.Payload) && ProbePayloadIndexValid; }
        }

        /// <summary>批 C P3b：卡片行控件（dd_uiprobe 重指用）——按「层/字段」在本次构建的行里定位按钮。
        /// 只读、零缓存、零反射、零扫树：扫描的就是 s_controlRows（每次重建同批清空），行 Field 由
        /// BuildMetaFieldRow / BuildControlRow 写入（= 层/字段 或 键名）。找不到 = null（如实报缺失）。</summary>
        private static Button ProbeCardRowButton(string layer, string field)
        {
            if (s_controlRows == null || string.IsNullOrEmpty(layer) || string.IsNullOrEmpty(field)) return null;
            string key = layer + "/" + field;
            for (int i = s_controlRows.Count - 1; i >= 0; i--)
            {
                ControlRow row = s_controlRows[i];
                if (row == null) continue;
                if (!string.Equals(row.Field, key, StringComparison.Ordinal)) continue;
                if (row.Button != null) return row.Button;
            }
            return null;
        }

        /// <summary>批 C P3b：某层某字段在当前定义下**应当渲染**（VisibleWhen 单源 = ForgePanelLayerNav.FieldsOf）。
        /// 这是纯 def 函数（不看行是否真建出来）⇒ 谓词有牙：行真丢了会落 absent_not_built。</summary>
        private static bool ProbeCardFieldVisible(string layer, string field)
        {
            if (s_workbench == null || s_workbench.EditorDefinition == null) return false;
            List<ForgeFieldMeta> fields = ForgePanelLayerNav.FieldsOf(s_workbench.EditorDefinition, layer);
            for (int i = 0; i < fields.Count; i++)
            {
                if (string.Equals(fields[i].Field, field, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>批 C P3b：选中的效果块是否某一种 kind（wire）。</summary>
        private static bool ProbeSelectedPayloadKindIs(string wire)
        {
            if (!ProbePayloadIndexValid) return false;
            SkillDefV3 def = s_workbench.EditorDefinition;
            return string.Equals(SkillV2Enums.ToWire(def.Payloads[s_selectedPayloadIndex].Kind), wire, StringComparison.Ordinal);
        }

        /// <summary>dd_uiprobe 真源：动作循环区段（行内「循环段」扭）已建。
        /// 批 C P3b 连带解：判定从「顶层 anim_spec 行可见」改为「基础卡 + 演出组展开」（anim_spec 归基础卡演出组）
        /// + 引导闭环 + 有名动作 + 无未知动作 token——与 BuildControlRow 里真正挂扭的条件同源。</summary>
        private static bool ProbeAnimLoopSectionOpen
        {
            get
            {
                if (!ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.CommonLayer)) return false;
                if (!s_presentationGroupOpen) return false;
                var def = s_workbench.EditorDefinition;
                if (def == null) return false;
                if (!AnimLoopEditorRules.IsChanneled(def)) return false;
                string raw = SkillForgeFieldAccess.GetValue(def, "anim_spec");
                if (string.IsNullOrEmpty(raw)) return false;
                if (PresentationResourceCatalog.FirstUnknownCastTrigger(raw) != null) return false;
                var spec = SkillActionParser.Parse(raw);
                return spec != null && !string.IsNullOrEmpty(spec.Trigger1);
            }
        }

        /// <summary>
        /// dd_uiprobe 区段判定（批 C P3b 版）。返回 true = 该区段当前未启用
        /// （元素缺失属合法、cond=feature_off）；false = 区段应当存在（缺失即真异常）。
        /// <para>**13 假功能区段（gate/year/slotreplace/truebody/environment/interruptmatrix/segment/modifier/
        /// combo/castqueue/resconvert/emptycast/passivelink）+ embedded 已整体退役**：case 摘除、目录条目摘除，
        /// 白名单见 tests/UiProbeWiringLockTests.cs 的 retiredSections（先例 = phase）。</para>
        /// </summary>
        public static bool ProbeFeatureOff(string section)
        {
            if (string.IsNullOrEmpty(section)) return false;
            switch (section)
            {
                // 卡片驱动三区段（RebuildParamPanel 单源分派）。
                case "payload": return !ProbePayloadSectionOpen;
                case "stageparam":
                    return !(ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.TargetingParams)
                        || ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.DeliveryParams));
                case "phase": return !ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.PhaseHooks);
                // 批 C P3b：embedded（内嵌载荷行助手）区段退役——三宿主里 empower 走触发卡 meta 行、empty_cast 属
                // 13 假功能、toggle 归投送卡开关行 ⇒ 无任何卡载体。与 phase 同口径保留死 case（目录已摘条目，
                // 白名单见 WiringLock retiredSections），不参与判红。
                case "embedded": return true;
                // 控制行拾取（anim_spec / sound_key 点选行只在 payload / stageparam 编辑器内建）。
                case "controlpick":
                    return !(ProbePayloadSectionOpen || ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.TargetingParams)
                        || ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.DeliveryParams));
                // 动作循环：扭已建且收起态 ⇒ animloop.area 未启用（合法收起）；扭未建 ⇒ animloop 未启用。
                case "animloop": return !ProbeAnimLoopSectionOpen;
                case "animloop.area": return !(ProbeAnimLoopSectionOpen && s_animLoopExpanded);
                // 下拉浮层（惰建：首次展开才建，收起不清引用）。
                case "dropdown": return s_dropdownCanvasGo == null;
                // D-19 阶段1 诊断探针：触发器只在浮层展开期在册（CloseDropdown 原子清 s_dropdownTrigger）
                // ⇒ 收起态缺失属**合法**（absent_feature_off）；浮层开着却读不到触发器 = 真异常（absent_not_built）。
                case "dropdown.trigger": return s_dropdownOverlay == null || !s_dropdownOverlay.gameObject.activeSelf;
                // ---- 19 编辑器归位后的卡谓词（退 3 重复 + 保留 3 归卡，逐区段一行）----
                // channel4（退 3 重复）：channel_hold 行组在触发卡；语义条件 = trigger.duration 行应当可见
                //（VisibleWhen: kind = channel_hold）。
                case "channel":
                    return !(ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.TriggerParams)
                        && ProbeCardFieldVisible(ForgeFieldMetaTable.LayerTrigger, "duration"));
                // empower8（退 3 重复）：empower 行组在触发卡；语义条件 = trigger.window_type 行应当可见
                //（VisibleWhen: kind = empower）。
                case "empower":
                    return !(ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.TriggerParams)
                        && ProbeCardFieldVisible(ForgeFieldMetaTable.LayerTrigger, "window_type"));
                // finisher2（退 3 重复）：处决窗口 = 效果块伤害的 execute / hp_threshold 行；语义条件 = 选中块是伤害块。
                case "finisher":
                    return !(ProbePayloadSectionOpen && ProbeSelectedPayloadKindIs("damage"));
                // toggle3（保留 3 归卡）：开关技 = 投送卡 zone 子层「开关技」行（写官方 toggle_origin）；
                // 语义条件 = toggle_origin 行应当可见（VisibleWhen: delivery.common.kind = persistent_zone）。
                case "toggle":
                    return !(ProbeGroupOpen(SkillForgeEditing.SkillForgeParamGroup.DeliveryParams)
                        && ProbeCardFieldVisible(ForgeFieldMetaTable.LayerDeliveryZone, "toggle_origin"));
                // controldr1（保留 3 归卡）：控制递减编辑器整块搬效果块卡（首块渲一次）。
                case "controldr":
                    return !ProbePayloadSectionOpen;
                // R-s2 s2e：拒收门红字行（有拒收才显示 ⇒ 隐藏 = 合法缺失）。
                case "libraryreject": return s_libraryRejectBtn == null || !s_libraryRejectBtn.gameObject.activeSelf;
                default: return false;
            }
        }

        // ---------- dd_uiprobe 波 2 元素级载体（追加于类尾，避免历史锚漂移） ----------
        // 规格 §5.1：一卡一字段；声明恰 1、赋值恰 1（在各创建方法体成功路径）、访问器只 return；
        // 返回原始字段引用（被销毁时保留伪 null，不归一、零写、零缓存、零反射、零扫树）。

        private static Button s_backdropBtn; // dd_uiprobe 波 2 载体（键=forge.backdrop）
        private static Button s_closeBtn; // dd_uiprobe 波 2 载体（键=forge.close）
        private static Button s_addPayloadBtn; // dd_uiprobe 波 2 载体（键=forge.addpayload）
        private static TMP_Text s_flowLabel; // 5b-2：「＋效果块」置灰原因文案载体（复用现成标题 label，不新增控件）
        private static string s_passiveAddStat;           // 5b-2 被动属性新增行：属性草稿（重建不丢）
        private static InputField s_passiveAddValueInput; // 5b-2 被动属性新增行：数值输入框（点击时现读）
        private static Button s_shareExportBtn; // dd_uiprobe 波 2 载体（键=forge.share.export）
        private static Button s_shareImportBtn; // dd_uiprobe 波 2 载体（键=forge.share.import）
        private static Button s_clearYesBtn; // dd_uiprobe 波 2 载体（键=forge.clearconfirm.yes）
        private static Button s_clearNoBtn; // dd_uiprobe 波 2 载体（键=forge.clearconfirm.no）
        private static Button s_dropdownBackdropBtn; // dd_uiprobe 波 2 载体（键=forge.dropdown.backdrop）
        private static Button s_shareBackdropBtn; // dd_uiprobe 波 2 载体（键=forge.share.backdrop）
        private static Button s_shareCloseBtn; // dd_uiprobe 波 2 载体（键=forge.share.close）
        private static Button s_shareWriteBtn; // dd_uiprobe 波 2 载体（键=forge.share.write）
        private static Button s_shareCopyBtn; // dd_uiprobe 波 2 载体（键=forge.share.copy）
        private static Button s_sharePasteBtn; // dd_uiprobe 波 2 载体（键=forge.share.paste）
        private static Button s_shareImportGoBtn; // dd_uiprobe 波 2 载体（键=forge.share.importcode）
        private static Button s_pickAnimBtn; // dd_uiprobe 波 2 载体（键=forge.pick.anim_spec）
        private static Button s_pickSoundBtn; // dd_uiprobe 波 2 载体（键=forge.pick.sound_key）
        private static Button s_controlDrOnBtn; // dd_uiprobe 波 2 载体（键=forge.controldr.on）

        // ---------- dd_uiprobe 波 2 索引族 42（规格 §2.4-2 / §5.2 / §6.4：容器 + 报数 + 复位） ----------
        // 载体协议：新增容器一律 private static readonly List<Button>（37 个）；cat / tier / template / ctlcycle /
        //   ctlselect 五个族复用既有容器（s_categoryBtns / s_previewRows / s_controlRows 等）。
        // 索引：42 族**全部 0 基**（§2.4-2 无 1 基族），与容器下标同基；越界 ⇒ null（越界判定归接线侧 family_overflow）。
        // Add 恰 1 处：在各创建方法/循环体内；创建失败（NativeTab 返 null）时照常 Add null 占位，保族索引与实体下标
        //   对齐（例外：forge.gate.param{j} 只收 Select 形参数行 —— 文本形参数本就没有按钮，无从占位）。
        // 复位：参数面板 32 族 → ProbeClearParamFamilyContainers（RebuildParamPanel 与 s_controlRows.Clear() 同批）；
        //   卡片 4 族 → ProbeClearCardFamilyContainers（RebuildCardFlow 入口）；dropdown 1 族 → OpenEnumDropdown 入口。
        //   缺复位会让同一次会话内的重建不断累积 ⇒ ProbeFamilyCount 报虚高基数（els 多出幻影行）。
        // 本块不进 R5-1 判据 1：StaticRefFieldPattern 只认 6 个 UGUI 单类型且要求 static 后紧跟类型名，
        //   readonly List<Button> 不匹配（§5.2 已登记新增族容器天然游离在判据 1 之外）。
        private static readonly List<Button> s_cardSelectBtns = new List<Button>(); // dd_uiprobe 族容器（forge.card.select）
        private static readonly List<Button> s_cardRemoveBtns = new List<Button>(); // dd_uiprobe 族容器（forge.card.remove）
        private static readonly List<Button> s_cardMoveLeftBtns = new List<Button>(); // dd_uiprobe 族容器（forge.card.movel）
        private static readonly List<Button> s_cardMoveRightBtns = new List<Button>(); // dd_uiprobe 族容器（forge.card.mover）
        private static readonly List<Button> s_dropdownOptionBtns = new List<Button>(); // dd_uiprobe 族容器（forge.dropdown.option）
        private static readonly List<Button> s_payloadKindBtns = new List<Button>(); // dd_uiprobe 族容器（forge.payload.kind）
        private static readonly List<Button> s_phaseBtns = new List<Button>(); // dd_uiprobe 族容器（forge.phase）
        private static readonly List<Button> s_phaseDelBtns = new List<Button>(); // dd_uiprobe 族容器（forge.phase.del）
        // 片 5b-2：五层新控件两族——主动/被动分流页签 + meta 行动作按钮（下拉/开关/造型/被动属性行等）
        private static readonly List<Button> s_metaRowBtns = new List<Button>(); // dd_uiprobe 族容器（forge.metarow）

        /// <summary>族容器 0 基取项（越界 / 未建 ⇒ null）；容器恒非 null（readonly 初始化器）。</summary>
        private static Button ProbeFamilyButtonAt(List<Button> items, int index)
        {
            if (items == null || index < 0 || index >= items.Count) return null;
            return items[index];
        }

        /// <summary>模板行族取项（s_previewRows[i].Button；行未建 / 按钮缺 ⇒ null）。</summary>
        private static Button ProbeTemplateButtonAt(int index)
        {
            if (index < 0 || index >= s_previewRows.Count) return null;
            PreviewRow row = s_previewRows[index];
            return row != null ? row.Button : null;
        }

        /// <summary>控制行族过滤谓词（forge.ctlcycle / forge.ctlselect 唯一一份，访问器与报数共用，禁第二份过滤）：
        /// ControlKind 匹配即收；Select 族额外排除 anim_spec / sound_key 两行 —— 它们在 BuildControlRow 里走「点选」分支
        /// （注册的是 forge.pick.* 的开资源选择器，不是 OpenSelectDropdown），混入会让族下标整体错位。</summary>
        private static bool ProbeIsControlRowOfKind(ControlRow row, SkillDefControlKind kind)
        {
            if (row == null || row.Control == null || row.Control.ControlKind != kind) return false;
            if (kind != SkillDefControlKind.Select) return true;
            return !string.Equals(row.Control.Field, "anim_spec", StringComparison.Ordinal)
                && !string.Equals(row.Control.Field, "sound_key", StringComparison.Ordinal);
        }

        /// <summary>控制行族基数（与访问器同一谓词，禁第二份过滤）。</summary>
        private static int ProbeControlRowCount(SkillDefControlKind kind)
        {
            int n = 0;
            for (int i = 0; i < s_controlRows.Count; i++)
            {
                if (ProbeIsControlRowOfKind(s_controlRows[i], kind)) n++;
            }
            return n;
        }

        /// <summary>控制行族 0 基取项（过滤后第 index 个；越界 / 未建 ⇒ null）。</summary>
        private static Button ProbeControlRowButtonAt(SkillDefControlKind kind, int index)
        {
            if (index < 0) return null;
            int seen = 0;
            for (int i = 0; i < s_controlRows.Count; i++)
            {
                ControlRow row = s_controlRows[i];
                if (!ProbeIsControlRowOfKind(row, kind)) continue;
                if (seen == index) return row.Button;
                seen++;
            }
            return null;
        }

        /// <summary>dd_uiprobe 波 2 族基数（规格 §2.2 / §6.4）：A / G 常量族报**常量真源**（= 目录 CountFrom 点名），
        /// 37 个运行族一律报**容器实际长度**（未建 ⇒ 0）；未知族 0。禁返回目录 Count —— 运行族目录 Count=0（§6.4 X-1 锁）。</summary>
        public static int ProbeFamilyCount(string family)
        {
            switch (family)
            {
                // A 常量族（BuildPanel/BuildRightColumn 无条件建，§2.4-2 BLK-1 订正）
                case "forge.cat": return SkillForgeCategoryLabels.All.Length + 1; // 8 类 + 「全部」
                // G 常量族（区段编辑器打开时才建；基数仍取常量真源，§2.4-2）
                // 运行族（R）：一律容器实长，未建 = 0
                case "forge.template": return s_previewRows.Count;
                case "forge.ctlcycle": return ProbeControlRowCount(SkillDefControlKind.Toggle);
                case "forge.ctlselect": return ProbeControlRowCount(SkillDefControlKind.Select);
                case "forge.card.select": return s_cardSelectBtns.Count;
                case "forge.card.remove": return s_cardRemoveBtns.Count;
                case "forge.card.movel": return s_cardMoveLeftBtns.Count;
                case "forge.card.mover": return s_cardMoveRightBtns.Count;
                case "forge.dropdown.option": return s_dropdownOptionBtns.Count;
                case "forge.payload.kind": return s_payloadKindBtns.Count;
                case "forge.metarow": return s_metaRowBtns.Count;
                case "forge.phase": return s_phaseBtns.Count;
                case "forge.phase.del": return s_phaseDelBtns.Count;
                default: return 0;
            }
        }

        /// <summary>参数面板族容器复位（RebuildParamPanel 与 s_controlRows.Clear() 同批调用）：32 个族的内容全部
        /// 由 RebuildParamPanel 调用树内的编辑器创建，故复位点放这里与控件行同批，一次覆盖、无遗漏。</summary>
        private static void ProbeClearParamFamilyContainers()
        {
            s_payloadKindBtns.Clear();
            s_phaseBtns.Clear();
            s_phaseDelBtns.Clear();
            s_metaRowBtns.Clear();
        }

        /// <summary>卡片流族容器复位（RebuildCardFlow 入口调用；卡片销毁后计数器归零，防跨重建累积）。</summary>
        private static void ProbeClearCardFamilyContainers()
        {
            s_cardSelectBtns.Clear();
            s_cardRemoveBtns.Clear();
            s_cardMoveLeftBtns.Clear();
            s_cardMoveRightBtns.Clear();
        }

        /// <summary>dd_uiprobe 条件隐藏证据（探针停手③ `forge.card{i}.remove`）：第 <paramref name="index"/> 张卡的 × 是否「按禁删规则
        /// 被 SetActive(false)」。禁删规则与 BuildFlowCard 隐藏 × 的两支同一真源：① Trigger/Passive 固有层卡；
        /// ② payloadIndex ≥ 0 且 SkillForgeEditing.IsLockedPayloadBlock（只读特殊机制块）。
        /// 判据 = 规则命中（同源 BuildCardFlow + IsLockedPayloadBlock 现算）AND 该 × 节点当前 activeSelf==false
        /// （不凭 activeSelf==false 无条件豁免：接线断开导致的消失规则算不出来 ⇒ 仍判 bad）。纯读取，零副作用。</summary>
        public static bool ProbeCardRemoveHiddenByRule(int index)
        {
            Button btn = ProbeFamilyButtonAt(s_cardRemoveBtns, index);
            if (btn == null || btn.gameObject.activeSelf) return false;
            var def = s_workbench != null ? s_workbench.EditorDefinition : null;
            if (def == null) return false;
            var cards = SkillForgeWorkbench.BuildCardFlow(def, s_presence);
            if (index < 0 || index >= cards.Count) return false;
            var node = cards[index];
            if (node.Kind == SkillForgeCardKind.Trigger || node.Kind == SkillForgeCardKind.Passive) return true;
            return node.PayloadIndex >= 0 && SkillForgeEditing.IsLockedPayloadBlock(def, node.PayloadIndex);
        }

        // ---------- 工坊面板动作按钮工厂（2026-12-19 尘拍方案 A：可点/不可点配色语义统一） ----------
        // 置于面板类尾（锚区之外）：新增成员不移动本类既有 file:line 锚。
        // 所有「可点/不可点」动作按钮一律经本包装创建：DdUiKit.NativeTab（撑建）+ SetActionButtonLook
        // （可点 = 深炭底 DisabledBg + idle 金框 + 顶部高光 + 暖白字；不可点 = 浅灰玻璃底 + 同色外框
        //  + 无高光 + 淡灰字）。只改外观，不碰 interactable / onClick。
        // 唯一例外 = 左栏类别筛选芯片 CatBtn（旧「选中 = 不可点 = 金」惯例，仍直接调 DdUiKit.NativeTab，不套新语义）。
        private static Button ForgeTab(
            Transform parent,
            string name,
            string label,
            Vector2 pos,
            Vector2 size,
            int fontSize,
            out TMP_Text tmpLabel)
        {
            // B35：角色界面「魂技工坊」入口钮（挂在技能子页签右上角）在角色面板里 ⇒ 与属性/技能/魂骨页签同皮肤（Legacy），
            // 且不套 SetActionButtonLook（那是工坊面板内动作钮的深炭底外观，与角色页签的 TabGlassIdle 底不同）。
            DdUiKit.UiSkinPalette skin = string.Equals(name, "SkillForgeEntry", StringComparison.Ordinal)
                ? DdUiKit.UiSkinPalette.Legacy : null;
            Button btn = DdUiKit.NativeTab(parent, name, label, pos, size, fontSize, out tmpLabel, skin);
            if (skin == null) DdUiKit.SetActionButtonLook(btn);
            return btn;
        }
    }

    // R1d C02 空态引导规则：R1d-r3 起迁到纯核心层 src/Core/SkillForgeEmptyStateRules.cs
    // （零 Unity 依赖，xUnit 可直测；本文件只做渲染接线）。
    // ================================================================================================
    // 片 1′（2026-12-07 魂技工坊换皮 · 模板源换轨）的辅助面。
    //
    // 为何集中在外置小类、而不是 SkillForgePanel 类内：UiProbeCatalog 的 `src/SkillForgePanel.cs:<行号>` 是
    // **逐行硬锚**（tests/UiProbeWiringLockTests.AccessorCoverage_SkillForgePanel 会回读该行正文核对创建调用），
    // 131 条锚横跨 210~7750 行 ⇒ 面板类内插入/删除任何一行都会让整段锚错位。故新增逻辑放这里（类体在面板类
    // 闭合之后、命名空间闭合之前，锚区之外），面板本体只留「一行调用替换」与「LoadSavedCustoms 三行等长替换」。
    // ================================================================================================
    internal static class SkillForgeBaselineLoader
    {
        /// <summary>v3 运行时库期望条数（2026-12-07 基线：578 主动 + 504 被动；**只用于诊断日志，不阻断加载**）。</summary>
        private const int ExpectedDefCount = 1082;

        /// <summary>条数异常只警告一次（每次开面板刷屏没有信息量；修好库后重启即可再看到）。</summary>
        private static bool s_countWarned;

        /// <summary>撞基线 id 被拒覆盖的已存定义（按 skill_id 去重，同一 id 每次开面板只警告一次）。</summary>
        private static readonly HashSet<string> s_rejectedBaselineOverwrites = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// 基线定义加载（片 1′ 换轨后 FromAllTemplates 的唯一数据源：v3 运行时库 1082 条，**带变体后缀 id**）。
        /// <para>路径与加载口径一律走 <see cref="SkillBaselineLibrary.LoadAll"/>：库文件名清单单源在
        /// <c>CoreTableCatalog.BuiltinLibraryFiles</c>，本文件**禁写库文件名字面量**（源码锁
        /// <c>SkillBaselineWiringLockTests</c> L1：该字面量在 src/ 只许出现在 CoreTableCatalog.cs）。</para>
        /// <para>LoadAll 内部已跑两道 lint 准入 + 逐条深拷贝，文件缺失/解析失败回落空表 ⇒ 面板退化为仅原型种子
        /// （与旧 CSV 缺失时同口径，不静默吞错）。</para>
        /// </summary>
        internal static List<SkillDefV3> LoadDefs()
        {
            try
            {
                List<SkillDefV3> list = SkillBaselineLibrary.LoadAll();
                if (list == null) return new List<SkillDefV3>();
                if (list.Count != ExpectedDefCount && !s_countWarned)
                {
                    // 不阻断：库随项目演进（条数变多是正常的）；但静默少一堆模板是排查噩梦 —— 留痕一次。
                    s_countWarned = true;
                    if (DouluoPlugin.Log != null)
                    {
                        DouluoPlugin.Log.LogWarning("[SkillForge] 基线 v3 库条数异常：期望 " + ExpectedDefCount
                            + "，实得 " + list.Count + "（状态=" + SkillBaselineLibrary.Status
                            + "，lint 拒载=" + SkillBaselineLibrary.RejectedCount
                            + "，源=" + SkillBaselineLibrary.SourcePath + "）");
                    }
                }
                return list;
            }
            catch (Exception e)
            {
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[SkillForge] 基线 v3 库加载失败：" + e.Message);
                return new List<SkillDefV3>();
            }
        }

        /// <summary>
        /// 片 1′（规格 §8 P0-2 第二道保险）：本地已存自定义与**基线模板**同 skill_id 时拒覆盖的人话日志。
        /// 为何要拦：换轨后基线 id 带变体后缀（<c>W01_A01a</c> 类），磁盘上同名的存量自定义会命中基线目录条目，
        /// 不拦就会把内置模板的定义换成用户版本（左栏看着是「基线」，右栏装的却是用户定义，换皮/复制全跟着跑偏）。
        /// </summary>
        internal static void NoteRejectedBaselineOverwrite(string skillId)
        {
            if (!s_rejectedBaselineOverwrites.Add(skillId ?? "")) return;
            if (DouluoPlugin.Log != null)
            {
                DouluoPlugin.Log.LogWarning("[SkillForge] 已存自定义「" + (skillId ?? "")
                    + "」与内置基线技能同 id，已拒绕覆盖模板目录条目（运行时合并层仍是用户胜，但工坊里不改内置模板）；"
                    + "建议把该自定义改名为 CUST_ 前缀后重新保存");
            }
        }
    }
}

// ================================================================================================
// M8-演出精校（动作循环单）：时间轴拖拽组件（文件级声明——Unity AddComponent 对嵌套 MonoBehaviour
// 支持不稳，全仓先例为同文件多顶层类，如 SkillChoreography.cs 的 DdAnimClipRunner）。
// scrub（进度条拖拽=预览对应帧）/ HandleA（起点柄 a）/ HandleB（终点柄 b）三合一：
// IDragHandler 消费拖拽（拖柄期间不滚动参数面板）；屏幕坐标→归一化 t 的换算只在组件内一处。
// ================================================================================================
internal sealed class AnimLoopDrag : MonoBehaviour, IDragHandler, IBeginDragHandler, IEndDragHandler
{
    public enum DragRole { Scrub, HandleA, HandleB }

    public DragRole Role = DragRole.Scrub;
    public RectTransform Track;
    public Action OnBegin;        // 由面板注入（松手提交/拖拽预览），组件零面板依赖
    public Action<float> OnMove;
    public Action OnCommit;

    public void OnBeginDrag(PointerEventData e)
    {
        if (OnBegin != null) OnBegin();
        Apply(e);
    }

    public void OnDrag(PointerEventData e)
    {
        Apply(e);
    }

    public void OnEndDrag(PointerEventData e)
    {
        Apply(e);
        if (OnCommit != null) OnCommit();
    }

    private void Apply(PointerEventData e)
    {
        if (Track == null || e == null) return;
        Canvas canvas = Track.GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Track, e.position, cam, out local)) return;
        Rect r = Track.rect;
        float t = r.width > 0.0001f ? (local.x - r.xMin) / r.width : 0f;
        if (t < 0f) t = 0f;
        if (t > 1f) t = 1f;
        if (OnMove != null) OnMove(t);
    }
}
