using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DouluoDalu
{
    // ============================================================================================
    // 数值配置批 b（spec-forge-ui-integral-2026-12-10 §19 四 / §20 E7+E5+E11）：
    // 技能库治理面板的**第二页「积分平衡」**。
    //
    // 为什么单开一个文件而不是塞进 SkillLibraryAdminPanel.cs（那是 850 行的老面板）：
    //   ① 页内容是一整块独立 UI（预设 / 9 帽 / 5 额度 / 50 分组分母 / 3 条提示），跟「技能库浏览」零共用状态；
    //   ② 老面板的 uiprobe src 锚是按行号钉的，把 400 行塞进去会让 9 条锚整体漂移（虽然 --apply 能重排，
    //      但一次大挪动 + 一次小挪动的回归面积差一个数量级）。
    //   本文件只被 SkillLibraryAdminPanel 调三个入口：Attach / SetVisible / Refresh，+ 探针转发。
    //
    // 三层分工（禁越界）：
    //   · 行清单 / 标签 / 值域 / 格式 / 文案 ⇒ Core `SkillIntegralBalanceRules`（本文件不写字面规则）；
    //   · cfg 读写 + 运行期快照刷新 ⇒ 宿主 `SkillGovernanceConfig.WriteLimit / WriteQuota / WriteStatDenominator /
    //     ApplyPresetAndRefresh`（本文件**不直接碰任何 ConfigEntry**，否则 Sanitize 与快照刷新会被绕过）；
    //   · 本文件只做「读一次 → 上屏 → 点一下 → 交宿主 → 再读一次」。
    //
    // 非房主：只读显示当前服设定值（按钮 interactable=false + 顶栏一句人话），与治理面板门禁同口径。
    // ============================================================================================
    public static class IntegralBalanceView
    {
        // ---- 几何（页内坐标；整个页占满面板内容区，自己带滚动框） ----
        private const float RowH = 24f;
        private const float LabelW = 300f;
        private const float ValueX = 306f;
        private const float ValueW = 120f;
        private const float MinusX = 434f;
        private const float PlusX = 466f;
        private const float HintX = 504f;

        private static RectTransform s_pageRoot;
        private static ScrollRect s_scroll;
        private static TMP_Text s_presetLabel;
        private static TMP_Text s_statusText;
        private static TMP_Text s_previewText;
        private static TMP_Text s_readonlyText;
        private static Func<bool> s_editGate;

        private static readonly List<Button> s_presetBtns = new List<Button>();
        private static readonly List<TMP_Text> s_presetLabels = new List<TMP_Text>();

        private static readonly List<Button> s_limitMinus = new List<Button>();
        private static readonly List<Button> s_limitPlus = new List<Button>();
        private static readonly List<TMP_Text> s_limitValues = new List<TMP_Text>();
        private static readonly List<float> s_limitSnapshot = new List<float>();

        private static readonly List<Button> s_quotaMinus = new List<Button>();
        private static readonly List<Button> s_quotaPlus = new List<Button>();
        private static readonly List<TMP_Text> s_quotaValues = new List<TMP_Text>();
        private static readonly List<float> s_quotaSnapshot = new List<float>();

        private static readonly List<Button> s_groupHeaders = new List<Button>();
        private static readonly List<RectTransform> s_groupBodies = new List<RectTransform>();
        private static readonly List<bool> s_groupExpanded = new List<bool>();

        private static readonly List<Button> s_denomMinus = new List<Button>();
        private static readonly List<Button> s_denomPlus = new List<Button>();
        private static readonly List<TMP_Text> s_denomValues = new List<TMP_Text>();
        private static readonly List<string> s_denomWires = new List<string>();
        private static readonly List<float> s_denomSnapshot = new List<float>();

        // 被动费率区（批 5）：只读文本块（35 键 + α），无按钮 ⇒ 不进任何 uiprobe 族。
        private static TMP_Text s_passiveRateText;
        private static TMP_Text s_passiveRateAlpha;

        private static bool s_built;

        // ============================================================================================
        // 入口：建页 / 显隐 / 重绘
        // ============================================================================================

        /// <summary>
        /// 在治理面板内容区建「积分平衡」页（一次性；幂等）。<paramref name="editGate"/> = 「本机能不能改 cfc」
        /// （房主/管理员）；返回 false 时全部按钮只读。
        /// </summary>
        public static void Attach(RectTransform parent, Vector2 pos, Vector2 size, Func<bool> editGate)
        {
            if (parent == null || s_built) return;
            s_editGate = editGate;
            s_built = true;

            RectTransform content;
            // r38 皮肤：独立面板列表底 = ScrollWoodFill（极轻半透，木纹透出）+ 白/亮字。
            s_scroll = DdUiKit.NativeScrollBox(parent, "IntegralBalanceScroll", pos, size, 3f, 4f, 6f, out content,
                DdUiKit.NativePalette.ScrollWoodFill, plainEdge: true);
            s_scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            s_scroll.scrollSensitivity = 40f;
            s_pageRoot = s_scroll.GetComponent<RectTransform>();

            BuildHeader(content);
            BuildLimitSection(content);
            BuildQuotaSection(content);
            BuildDenominatorSections(content);
            BuildPassiveRateSection(content);

            s_pageRoot.gameObject.SetActive(false);
        }

        /// <summary>页显隐（关掉时不动任何值与 cfg）。</summary>
        public static void SetVisible(bool visible)
        {
            if (s_pageRoot == null) return;
            s_pageRoot.gameObject.SetActive(visible);
            if (visible) Refresh();
        }

        /// <summary>是否已建（探针/面板用）。</summary>
        public static bool Built { get { return s_built && s_pageRoot != null; } }

        /// <summary>是否可见（探针口径：内部可见态）。</summary>
        public static bool Visible { get { return Built && s_pageRoot.gameObject.activeSelf; } }

        // ============================================================================================
        // 一、顶栏：预设三档 + 当前模式 + 只读提示 + 状态行
        // ============================================================================================

        private static void BuildHeader(RectTransform content)
        {
            var title = AddText(content, "PresetTitle", 0f, 2f, 340f, 20f, 12, DdUiKit.NativePalette.Label,
                TextAnchor.MiddleLeft);
            if (title != null) title.text = "积分平衡预设（一键套一组额度 + 全部分母）";

            var row = AddRow(content, RowH + 4f);
            for (int i = 0; i < SkillIntegralBalanceRules.SelectablePresets.Count; i++)
            {
                SkillIntegralPreset preset = SkillIntegralBalanceRules.SelectablePresets[i];
                int captured = (int)preset;
                TMP_Text label;
                var btn = DdUiKit.NativeTab(row, "Preset" + i, SkillIntegralBalanceRules.PresetButtonLabel(preset),
                    new Vector2(2f + i * 92f, 2f), new Vector2(86f, 22f), 12, out label);
                s_presetBtns.Add(btn);
                s_presetLabels.Add(label);
                if (btn == null) continue;
                btn.navigation = new Navigation { mode = Navigation.Mode.None };
                btn.onClick.AddListener(delegate { OnClickPreset((SkillIntegralPreset)captured); });
            }

            s_presetLabel = AddText(content, "PresetLabel", 0f, 0f, 760f, 20f, 12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft);
            s_statusText = AddText(content, "Status", 0f, 0f, 780f, 18f, 11, DdUiKit.NativePalette.Accent, TextAnchor.MiddleLeft);
            s_readonlyText = AddText(content, "ReadonlyHint", 0f, 0f, 780f, 18f, 11, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft);

            var secLimits = AddText(content, "LimitsTitle", 0f, 0f, 780f, 20f, 12, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft);
            if (secLimits != null) secLimits.text = "治理上限（世界硬天花板：所有技能含已实装都受这里约束）";
        }

        private static void BuildLimitSection(RectTransform content)
        {            IReadOnlyList<SkillBalanceLimitSpec> rows = SkillIntegralBalanceRules.LimitRows;
            for (int i = 0; i < rows.Count; i++)
            {
                SkillBalanceLimitSpec spec = rows[i];
                SkillBalanceLimit field = spec.Field;
                var row = AddRow(content, RowH);

                var label = AddText(row, "Label", 2f, 2f, LabelW, RowH - 4f, 12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft);
                if (label != null) label.text = spec.Label;
                var hint = AddText(row, "Hint", HintX, 2f, 372f, RowH - 4f, 10, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft);
                TMP_Text valueText;
                var minus = DdUiKit.NativeTab(row, "Minus", "−", new Vector2(MinusX, 1f), new Vector2(26f, RowH - 2f), 13, out TMP_Text _);
                var plus = DdUiKit.NativeTab(row, "Plus", "＋", new Vector2(PlusX, 1f), new Vector2(26f, RowH - 2f), 13, out TMP_Text _);
                valueText = AddText(row, "Value", ValueX, 2f, ValueW, RowH - 4f, 12, DdUiKit.NativePalette.Num, TextAnchor.MiddleRight);
                s_limitMinus.Add(minus);
                s_limitPlus.Add(plus);
                s_limitValues.Add(valueText);
                s_limitSnapshot.Add(0f);
                if (minus != null)
                {
                    minus.navigation = new Navigation { mode = Navigation.Mode.None };
                    minus.onClick.AddListener(delegate { OnClickStepLimit(field, -1); });
                }
                if (plus != null)
                {
                    plus.navigation = new Navigation { mode = Navigation.Mode.None };
                    plus.onClick.AddListener(delegate { OnClickStepLimit(field, 1); });
                }
                // 提示行文本在 Refresh 里填（它随 cfg 变：尾句里带着当前帽值）
                _limitHintTexts.Add(hint);
            }

            var secQuota = AddText(content, "QuotaTitle", 0f, 0f, 780f, 20f, 12, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft);
            if (secQuota != null) secQuota.text = "积分额度（设计预算；改完下一行立刻重算 → 「实时」的判据面）";
        }

        private static readonly List<TMP_Text> _limitHintTexts = new List<TMP_Text>();

        private static void BuildQuotaSection(RectTransform content)        {
            IReadOnlyList<SkillBalanceQuotaSpec> rows = SkillIntegralBalanceRules.QuotaRows;
            for (int i = 0; i < rows.Count; i++)
            {
                SkillBalanceQuotaSpec spec = rows[i];
                SkillBalanceQuota field = spec.Field;
                var row = AddRow(content, RowH);

                var label = AddText(row, "Label", 2f, 2f, LabelW + 80f, RowH - 4f, 12, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft);
                if (label != null) label.text = spec.Label;
                var minus = DdUiKit.NativeTab(row, "Minus", "−", new Vector2(MinusX + 84f, 1f), new Vector2(26f, RowH - 2f), 13, out TMP_Text _);
                var plus = DdUiKit.NativeTab(row, "Plus", "＋", new Vector2(PlusX + 84f, 1f), new Vector2(26f, RowH - 2f), 13, out TMP_Text _);
                var valueText = AddText(row, "Value", ValueX + 4f, 2f, ValueW, RowH - 4f, 12, DdUiKit.NativePalette.Num, TextAnchor.MiddleRight);
                s_quotaMinus.Add(minus);
                s_quotaPlus.Add(plus);
                s_quotaValues.Add(valueText);
                s_quotaSnapshot.Add(0f);
                if (minus != null)
                {
                    minus.navigation = new Navigation { mode = Navigation.Mode.None };
                    minus.onClick.AddListener(delegate { OnClickStepQuota(field, -1); });
                }
                if (plus != null)
                {
                    plus.navigation = new Navigation { mode = Navigation.Mode.None };
                    plus.onClick.AddListener(delegate { OnClickStepQuota(field, 1); });
                }
            }

            s_previewText = AddText(content, "QuotaPreview", 2f, 0f, 800f, 34f, 11, DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft);

            var secDen = AddText(content, "DenomTitle", 0f, 0f, 780f, 20f, 12, DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft);
            if (secDen != null) secDen.text = "属性分母（54 键按类分组折叠：分母越大越便宜；≤ 0 会被引擎回落出厂值）";
        }

        private static void BuildDenominatorSections(RectTransform content)
        {
            IReadOnlyList<ForgeStatGroup> groups = SkillIntegralBalanceRules.Groups;
            for (int g = 0; g < groups.Count; g++)
            {
                ForgeStatGroup group = groups[g];
                IReadOnlyList<SkillBalanceDenominatorRow> rows = SkillIntegralBalanceRules.DenominatorRows(group);
                s_groupExpanded.Add(g == 0); // 首组默认展开（其余折叠：50 行一次铺开没人看得下去）

                TMP_Text headerLabel;
                var header = DdUiKit.NativeTab(content, "Group" + g,
                    "> " + SkillIntegralBalanceRules.GroupLabel(group) + "（" + rows.Count + " 键）",
                    Vector2.zero, new Vector2(0f, RowH), 12, out headerLabel);
                s_groupHeaders.Add(header);
                if (header != null)
                {
                    var headerLayout = header.gameObject.AddComponent<LayoutElement>();
                    headerLayout.preferredHeight = RowH;
                    header.navigation = new Navigation { mode = Navigation.Mode.None };
                    int captured = g;
                    header.onClick.AddListener(delegate { OnClickGroupHeader(captured); });
                }

                var body = DdUiKit.NewRect(content, "GroupBody" + g, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f));
                body.anchoredPosition = Vector2.zero;
                var bodyLayout = body.gameObject.AddComponent<VerticalLayoutGroup>();
                bodyLayout.spacing = 2f;
                bodyLayout.childAlignment = TextAnchor.UpperLeft;
                bodyLayout.childControlWidth = true;
                bodyLayout.childControlHeight = true;
                bodyLayout.childForceExpandWidth = true;
                bodyLayout.childForceExpandHeight = false;
                var fitter = body.gameObject.AddComponent<ContentSizeFitter>();
                fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                s_groupBodies.Add(body);

                for (int i = 0; i < rows.Count; i++)
                {
                    SkillBalanceDenominatorRow row = rows[i];
                    string wire = row.Wire;
                    var rowRoot = AddRow(body, RowH);
                    var label = AddText(rowRoot, "Label", 12f, 2f, LabelW, RowH - 4f, 11, DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft);
                    if (label != null) label.text = row.Label + "（" + wire + "）";
                    float step = DenominatorStep(row.CoreDefault);
                    var minus = DdUiKit.NativeTab(rowRoot, "Minus", "−", new Vector2(MinusX, 1f), new Vector2(26f, RowH - 2f), 12, out TMP_Text _);
                    var plus = DdUiKit.NativeTab(rowRoot, "Plus", "＋", new Vector2(PlusX, 1f), new Vector2(26f, RowH - 2f), 12, out TMP_Text _);
                    var valueText = AddText(rowRoot, "Value", ValueX, 2f, ValueW, RowH - 4f, 11, DdUiKit.NativePalette.Num, TextAnchor.MiddleRight);
                    var stepText = AddText(rowRoot, "Step", HintX, 2f, 120f, RowH - 4f, 10, DdUiKit.NativePalette.DimText, TextAnchor.MiddleLeft);
                    if (stepText != null) stepText.text = "步长 " + SkillIntegralBalanceRules.FormatDenominator(step);
                    s_denomMinus.Add(minus);
                    s_denomPlus.Add(plus);
                    s_denomValues.Add(valueText);
                    s_denomWires.Add(wire);
                    s_denomSnapshot.Add(0f);
                    if (minus != null)
                    {
                        minus.navigation = new Navigation { mode = Navigation.Mode.None };
                        float capturedStep = step;
                        minus.onClick.AddListener(delegate { OnClickStepDenominator(wire, -capturedStep); });
                    }
                    if (plus != null)
                    {
                        plus.navigation = new Navigation { mode = Navigation.Mode.None };
                        float capturedStep = step;
                        plus.onClick.AddListener(delegate { OnClickStepDenominator(wire, capturedStep); });
                    }
                }

                body.gameObject.SetActive(s_groupExpanded[g]);
            }
        }

        /// <summary>
        /// 被动费率区（批 5 新区，**只读展示**）：35 键逐行「中文（wire） 费率 内置最大」+ α 行 + 口径注记。
        /// <para>为什么只读：改价入口是「治理-被动费率」cfg 段（房主锁、联机双方同值，与分母同一套写面纪律）；
        /// 面板只负责把「引擎此刻实际用的费率」摊开给人看，不另开一条写路径（避免两处写值互相覆盖）。</para>
        /// </summary>
        private static void BuildPassiveRateSection(RectTransform content)
        {
            var title = AddText(content, "PassiveRateTitle", 0f, 0f, 780f, 20f, 12,
                DdUiKit.NativePalette.Label, TextAnchor.MiddleLeft);
            if (title != null) title.text = "被动费率（单源 PassiveEffectRates；被动按属性行计费，与主动共用额度）";

            s_passiveRateAlpha = AddText(content, "PassiveRateAlpha", 0f, 0f, 780f, 18f, 11,
                DdUiKit.NativePalette.BodyText, TextAnchor.MiddleLeft);

            IReadOnlyList<SkillBalancePassiveRateRow> rows = SkillIntegralBalanceRules.PassiveRateRows();
            s_passiveRateText = AddText(content, "PassiveRateRows", 0f, 0f, 780f, Mathf.Max(60f, rows.Count * 14f), 10,
                DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft);
            if (s_passiveRateText != null)
            {
                s_passiveRateText.textWrappingMode = TextWrappingModes.Normal;
                s_passiveRateText.overflowMode = TextOverflowModes.Overflow;
            }

            var hint = AddText(content, "PassiveRateHint", 0f, 0f, 780f, 32f, 10,
                DdUiKit.NativePalette.DimText, TextAnchor.UpperLeft);
            if (hint != null)
            {
                hint.textWrappingMode = TextWrappingModes.Normal;
                hint.text = SkillIntegralBalanceRules.PassiveRateSectionHint;
            }
        }

        /// <summary>被动费率区文字（只读；刷新时重拼：cfg 覆盖/α 改了下一帧就变）。</summary>
        private static string PassiveRateLines()
        {
            IReadOnlyList<SkillBalancePassiveRateRow> rows = SkillIntegralBalanceRules.PassiveRateRows();
            var sb = new System.Text.StringBuilder(1024);
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                SkillBalancePassiveRateRow row = rows[i];
                sb.Append(row.Label).Append("（").Append(row.Wire).Append("）  ")
                  .Append(SkillIntegralBalanceRules.FormatDenominator(row.EffectiveRate)).Append(" 分/单位");
                sb.Append("（内置最大 ").Append(SkillIntegralBalanceRules.FormatDenominator(row.DoseMaxBuiltin)).Append("）");
            }
            return sb.ToString();
        }

        /// <summary>分母的「一格」= 出厂值的 1/10 取整到 1/0.5/0.1 之一（20 ⇒ 1；200 ⇒ 10；2.5 ⇒ 0.25）。</summary>
        private static float DenominatorStep(float coreDefault)
        {
            if (!(coreDefault > 0f)) return 1f;
            float tenth = coreDefault / 10f;
            if (tenth >= 10f) return 10f;
            if (tenth >= 1f) return (float)Math.Round((double)tenth);
            if (tenth >= 0.5f) return 0.5f;
            return 0.1f;
        }

        // ============================================================================================
        // 二、重绘（每次改值都重读 cfg —— 「实时」= 读 cfg，不是缓存）
        // ============================================================================================

        /// <summary>重读 cfg 上屏（面板打开 / 每次编辑 / 预设套用后调用）。</summary>
        public static void Refresh()
        {
            if (!s_built) return;
            bool canEdit = EvaluateEditGate();
            SkillGovernanceLimitValues limits = SkillGovernanceConfig.Limits();

            // ---- 预设 ----
            SkillIntegralPreset current = SkillGovernanceConfig.CurrentIntegralPreset();
            if (s_presetLabel != null) s_presetLabel.text = SkillIntegralBalanceRules.DerivedPresetLabel(current);
            for (int i = 0; i < s_presetLabels.Count; i++)
            {
                if (s_presetLabels[i] == null) continue;
                bool active = (int)SkillIntegralBalanceRules.SelectablePresets[i] == (int)current;
                // r37：选中 = 深琥珀金底 + 暖白字（与技能库/管理面板页签同口径）
                DdUiKit.SetTabSelected(i < s_presetBtns.Count ? s_presetBtns[i] : null, s_presetLabels[i], active);
            }
            for (int i = 0; i < s_presetBtns.Count; i++)
            {
                if (s_presetBtns[i] != null) s_presetBtns[i].interactable = canEdit;
            }
            if (s_readonlyText != null)
            {
                s_readonlyText.text = canEdit
                    ? "身份：房主/管理员 ⇒ 可编辑（写入本服 cfg，本机立即生效；联机其他端由配置同步推送）"
                    : "身份：非房主 ⇒ 只读显示当前服设定值（改动请找服主）";
            }

            // ---- 治理帽 9 行 ----
            IReadOnlyList<SkillBalanceLimitSpec> limitRows = SkillIntegralBalanceRules.LimitRows;
            for (int i = 0; i < limitRows.Count; i++)
            {
                SkillBalanceLimit field = limitRows[i].Field;
                float value = SkillIntegralBalanceRules.ReadLimit(field, limits);
                if (i < s_limitSnapshot.Count) s_limitSnapshot[i] = value;
                if (i < s_limitValues.Count && s_limitValues[i] != null)
                {
                    s_limitValues[i].text = SkillIntegralBalanceRules.FormatLimit(field, value) + limitRows[i].Unit;
                }
                if (i < _limitHintTexts.Count && _limitHintTexts[i] != null)
                {
                    _limitHintTexts[i].text = SkillIntegralBalanceRules.LimitRuntimeHint(field);
                }
                SetInteractable(s_limitMinus, i, canEdit);
                SetInteractable(s_limitPlus, i, canEdit);
            }

            // ---- 额度 5 行 ----
            IReadOnlyList<SkillBalanceQuotaSpec> quotaRows = SkillIntegralBalanceRules.QuotaRows;
            for (int i = 0; i < quotaRows.Count; i++)
            {
                SkillBalanceQuota field = quotaRows[i].Field;
                float value = SkillIntegralBalanceRules.ReadQuota(field, limits);
                if (i < s_quotaSnapshot.Count) s_quotaSnapshot[i] = value;
                if (i < s_quotaValues.Count && s_quotaValues[i] != null)
                {
                    s_quotaValues[i].text = SkillIntegralBalanceRules.FormatQuota(field, value);
                }
                SetInteractable(s_quotaMinus, i, canEdit);
                SetInteractable(s_quotaPlus, i, canEdit);
            }

            // ---- 分母（50 行）----
            for (int i = 0; i < s_denomWires.Count; i++)
            {
                float value = SkillIntegralBalanceRules.DenominatorOf(s_denomWires[i]);
                if (i < s_denomSnapshot.Count) s_denomSnapshot[i] = value;
                if (i < s_denomValues.Count && s_denomValues[i] != null)
                {
                    s_denomValues[i].text = SkillIntegralBalanceRules.FormatDenominator(value);
                }
                SetInteractable(s_denomMinus, i, canEdit);
                SetInteractable(s_denomPlus, i, canEdit);
            }

            // ---- 分组折叠标题 ----
            for (int g = 0; g < s_groupHeaders.Count; g++)
            {
                if (s_groupHeaders[g] != null) s_groupHeaders[g].interactable = true;
                if (g < s_groupBodies.Count && s_groupBodies[g] != null)
                {
                    s_groupBodies[g].gameObject.SetActive(s_groupExpanded[g]);
                }
            }
            RefreshGroupHeaderLabels();

            // ---- 被动费率（35 键；只读，现读 cfg 覆盖与 α）----
            if (s_passiveRateAlpha != null) s_passiveRateAlpha.text = SkillIntegralBalanceRules.PassiveRateAlphaText();
            if (s_passiveRateText != null)
            {
                s_passiveRateText.text = PassiveRateLines();
                var lay = s_passiveRateText.GetComponent<LayoutElement>();
                if (lay != null) lay.preferredHeight = Mathf.Max(60f, SkillIntegralBalanceRules.PassiveRateRows().Count * 14f);
            }

            // ---- 实时重算预览 ----
            if (s_previewText != null) s_previewText.text = SkillIntegralBalanceRules.QuotaPreviewLine(SkillForgeDesignYearRules.SlotCount, 0);
        }

        private static void RefreshGroupHeaderLabels()
        {
            IReadOnlyList<ForgeStatGroup> groups = SkillIntegralBalanceRules.Groups;
            for (int g = 0; g < s_groupHeaders.Count && g < groups.Count; g++)
            {
                if (s_groupHeaders[g] == null) continue;
                TMP_Text label = s_groupHeaders[g].GetComponentInChildren<TMP_Text>();
                if (label == null) continue;
                int count = SkillIntegralBalanceRules.DenominatorRows(groups[g]).Count;
                label.text = (s_groupExpanded[g] ? "v " : "> ") + SkillIntegralBalanceRules.GroupLabel(groups[g])
                    + "（" + count + " 键）";
            }
        }

        private static void SetInteractable(List<Button> list, int index, bool canEdit)
        {
            if (index < 0 || index >= list.Count || list[index] == null) return;
            list[index].interactable = canEdit;
        }

        private static bool EvaluateEditGate()
        {
            try
            {
                return s_editGate == null || s_editGate();
            }
            catch (Exception e)
            {
                // 门禁求值失败 = 不可编辑（fail-closed），并且要留痕而不是静默只读
                if (DouluoPlugin.Log != null) DouluoPlugin.Log.LogWarning("[IntegralBalance] edit gate failed: " + e.Message);
                return false;
            }
        }

        // ============================================================================================
        // 三、点击（全部交宿主写面；本类不碰 ConfigEntry）
        // ============================================================================================

        private static void OnClickPreset(SkillIntegralPreset preset)
        {
            if (!EvaluateEditGate()) return;
            int applied = SkillGovernanceConfig.ApplyPresetAndRefresh(preset);
            if (s_statusText != null)
            {
                s_statusText.text = applied > 0
                    ? "已套用「" + SkillIntegralBalanceRules.PresetButtonLabel(preset) + "」：写入 " + applied + " 键（额度 + 全部分母）；本页数值已刷新"
                    : "「" + SkillIntegralBalanceRules.PresetButtonLabel(preset) + "」未写入任何键（预设档不可套或 cfg 未绑定）";
            }
            Refresh();
        }

        private static void OnClickStepLimit(SkillBalanceLimit field, int direction)
        {
            if (!EvaluateEditGate()) return;
            float current = SkillIntegralBalanceRules.ReadLimit(field, SkillGovernanceConfig.Limits());
            float next = SkillIntegralBalanceRules.StepLimit(field, current, direction);
            SkillGovernanceConfig.WriteLimit(field, next);
            Refresh();
        }

        private static void OnClickStepQuota(SkillBalanceQuota field, int direction)
        {
            if (!EvaluateEditGate()) return;
            float current = SkillIntegralBalanceRules.ReadQuota(field, SkillGovernanceConfig.Limits());
            float next = SkillIntegralBalanceRules.StepQuota(field, current, direction);
            SkillGovernanceConfig.WriteQuota(field, next);
            Refresh();
        }

        private static void OnClickStepDenominator(string wire, float delta)
        {
            if (!EvaluateEditGate()) return;
            if (string.IsNullOrEmpty(wire)) return;
            float current = SkillIntegralBalanceRules.DenominatorOf(wire);
            float next;
            if (!SkillIntegralBalanceRules.TrySanitizeDenominator(current + delta, out next)) return;
            SkillGovernanceConfig.WriteStatDenominator(wire, next);
            Refresh();
        }

        private static void OnClickGroupHeader(int groupIndex)
        {
            if (groupIndex < 0 || groupIndex >= s_groupExpanded.Count) return;
            s_groupExpanded[groupIndex] = !s_groupExpanded[groupIndex];
            Refresh();
        }

        // ============================================================================================
        // 四、布局小工具（页内只有「文本行」与「按钮行」两种）
        // ============================================================================================

        private static TMP_Text AddText(RectTransform parent, string name, float x, float y, float w, float h,
                                        int fontSize, Color color, TextAnchor align)
        {
            var text = DdUiKit.NativeText(parent, name, new Vector2(x, y), new Vector2(w, h), fontSize, color, align, false);
            if (text != null)
            {
                text.enableAutoSizing = false;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.overflowMode = TextOverflowModes.Ellipsis;
            }
            var layout = text != null ? text.gameObject.AddComponent<LayoutElement>() : null;
            if (layout != null) layout.preferredHeight = h;
            return text;
        }

        private static RectTransform AddRow(RectTransform parent, float height)
        {
            var row = DdUiKit.NewRect(parent, "Row", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f));
            row.anchoredPosition = Vector2.zero;
            row.sizeDelta = new Vector2(0f, height);
            var layout = row.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = height;
            layout.minHeight = height;
            return row;
        }

        // ============================================================================================
        // 五、dd_uiprobe 元素级探针（纯读取；绝不触发回调/改状态）
        //   转发口在 SkillLibraryAdminPanel.ProbeElement（目录 host 仍是那个老面板）。
        // ============================================================================================

        /// <summary>族/键 → 按钮（未建 / 未知 / 越界 ⇒ null）。<paramref name="family"/> 不含下标。</summary>
        public static Button ProbeElementButton(string family, int index)
        {
            if (family == null) return null;
            switch (family)
            {
                case "skilllibadmin.balance.preset":
                    return index >= 0 && index < s_presetBtns.Count ? s_presetBtns[index] : null;
                case "skilllibadmin.balance.limit":
                    return index >= 0 && index < s_limitMinus.Count ? s_limitMinus[index] : null;
                case "skilllibadmin.balance.limitup":
                    return index >= 0 && index < s_limitPlus.Count ? s_limitPlus[index] : null;
                case "skilllibadmin.balance.quota":
                    return index >= 0 && index < s_quotaMinus.Count ? s_quotaMinus[index] : null;
                case "skilllibadmin.balance.quotaup":
                    return index >= 0 && index < s_quotaPlus.Count ? s_quotaPlus[index] : null;
                case "skilllibadmin.balance.denom":
                    return index >= 0 && index < s_denomMinus.Count ? s_denomMinus[index] : null;
                case "skilllibadmin.balance.denomup":
                    return index >= 0 && index < s_denomPlus.Count ? s_denomPlus[index] : null;
                case "skilllibadmin.balance.group":
                    return index >= 0 && index < s_groupHeaders.Count ? s_groupHeaders[index] : null;
                default: return null;
            }
        }

        /// <summary>族基数报数（未建 ⇒ 0；未知族 ⇒ 0）。禁返回目录 Count。</summary>
        public static int ProbeFamilyCount(string family)
        {
            if (!s_built) return 0;
            switch (family)
            {
                case "skilllibadmin.balance.preset": return s_presetBtns.Count;
                case "skilllibadmin.balance.limit":
                case "skilllibadmin.balance.limitup": return s_limitMinus.Count;
                case "skilllibadmin.balance.quota":
                case "skilllibadmin.balance.quotaup": return s_quotaMinus.Count;
                case "skilllibadmin.balance.denom":
                case "skilllibadmin.balance.denomup": return s_denomMinus.Count;
                case "skilllibadmin.balance.group": return s_groupHeaders.Count;
                default: return 0;
            }
        }
    }
}
