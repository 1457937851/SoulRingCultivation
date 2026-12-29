using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 可视化成长路线 · B4：成长路线面板（GrowthRoutePanel.cs）**宿主面源码锁**（spec §8.2 八段锁）。
    ///
    /// <para>为什么必须锁：GrowthRoutePanel.cs 是 UI 层，tests 不引用宿主工程（只引用 Core）⇒
    /// 「UI 不自算公式 / 写档只经 GrowthRouteRuntime / 模态入栈 / 探针接线 / 入口与关窗」只能用文本断言钉住。
    /// 锚点一律用方法签名 / 字面量调用点（不用行号）。</para>
    ///
    /// <para>锁面：① 面板不自算公式（只调 GrowthRoutePreviewRules / PickRules / ForgeRules）
    /// ② 写档只经 GrowthRouteRuntime.Try* + 选技池走 SkillSystem.GrantPoolViewOf
    /// ③ UiModalIds.GrowthRoute 存在且被 UiModalStack.Open/Close 使用
    /// ④ 探针属性 + Esc 预处理器注册 + 零 catch
    /// ⑤ 入口接线（CraftingTabHost.BuildCharViews + GrowthRoutePanel.BuildEntry）
    /// ⑥ 退世界 / 背包隐藏 HideIfOpen 接线
    /// ⑦ 探针目录与 ConsoleCommands 宿主分派认识 growth
    /// ⑧ 变异自证（锁自称 ≠ 锁有效）。</para>
    /// </summary>
    public sealed class GrowthRoutePanelLockTests
    {
        private const string PanelFile = "GrowthRoutePanel.cs";

        // ============================================================================================
        // 一、UI 层不自算公式
        // ============================================================================================

        [Fact]
        public void SourceLock01_PanelHasNoRuleArithmetic()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Empty(FormulaHits(code));
        }

        [Fact]
        public void SourceLock01b_PanelCallsCoreSingleSource()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            // 预览 / 弹窗 / 上限行 / 文字分段一律走 Core GrowthRoutePreviewRules（禁自己拼公式/颜色分段）
            Assert.Contains("GrowthRoutePreviewRules.BuildCapLineRuns(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.BuildSlotAdviceRunsForSkill(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.BuildSkillPreview(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.BuildMismatchDialog(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePreviewRules.FormatYear(", code, StringComparison.Ordinal);
            // 选技灰原因 / 折叠判据 / 变体兄弟提示一律走 GrowthRoutePickRules
            Assert.Contains("GrowthRoutePickRules.Evaluate(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePickRules.IsRowVisible(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePickRules.DefaultExpanded(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePickRules.IsCurrentTier(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePickRules.VariantSiblingHint(", code, StringComparison.Ordinal);
            // 选技池 = 与吸环授予同一份（SkillSystem.GrantPoolViewOf）
            Assert.Contains("SkillSystem.GrantPoolViewOf(", code, StringComparison.Ordinal);
            // 原必定技被路线覆盖的灰字文案走 Core 单源
            Assert.Contains("GrowthRouteForgeRules.CoveredFixedHintZh(", code, StringComparison.Ordinal);
            // 第 7 槽 / 槽上限 / 档位钳制一律 Core 单源
            Assert.Contains("GrowthRouteRules.TrueBodySlot", code, StringComparison.Ordinal);
            Assert.Contains("SkillForgeIntegralRules.SlotCap(", code, StringComparison.Ordinal);
            Assert.Contains("SkillForgeDesignYearRules.ClampSlot(", code, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 二、写档只经运行时唯一口
        // ============================================================================================

        [Fact]
        public void SourceLock02_WritesGoThroughRuntimePortsOnly()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            // 绝不直接摸世界档案 / 客机快照 / 直接落盘
            Assert.False(HasProfileStoreAccess(code), "面板不得直摸 WorldProfileStore");
            Assert.DoesNotContain("WorldProfileEntry", code, StringComparison.Ordinal);
            Assert.DoesNotContain("s_clientGrowth", code, StringComparison.Ordinal);
            Assert.DoesNotContain(".Growth[", code, StringComparison.Ordinal);
            Assert.DoesNotContain("GrowthRouteCodec.", code, StringComparison.Ordinal);
            Assert.DoesNotContain(".Save(", code, StringComparison.Ordinal);
            // 读 / 写唯一口
            Assert.Contains("GrowthRouteRuntime.CurrentRoute(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRouteRuntime.PresetAt(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRouteRuntime.TrySaveRoute(", code, StringComparison.Ordinal);
            // B5 · M3/m5：预设直存草稿（不再提交当前路线）+ 删除单个预设走 TryClearPreset
            Assert.Contains("GrowthRouteRuntime.TrySaveSlotsAsPreset(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRouteRuntime.TryClearPreset(", code, StringComparison.Ordinal);
            Assert.Contains("GrowthRouteRuntime.TryApplyPreset(", code, StringComparison.Ordinal);
            // 零 catch（Gate b 新文件额度 0）
            Assert.Equal(0, CountOf(code, "catch"));
        }

        // ============================================================================================
        // 三、模态入栈与 Esc 契约
        // ============================================================================================

        [Fact]
        public void SourceLock03_ModalIdConstExistsAndStackIsUsed()
        {
            string ids = ReadSource("src", "UiModalIds.cs");
            Assert.Contains("public const string GrowthRoute = \"GrowthRoute\";", ids, StringComparison.Ordinal);

            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Contains("public const string ModalId = UiModalIds.GrowthRoute;", code, StringComparison.Ordinal);
            Assert.Contains("UiModalStack.Open(ModalId, Hide)", code, StringComparison.Ordinal);
            Assert.Contains("UiModalStack.Close(ModalId)", code, StringComparison.Ordinal);
            // Esc 归 UiModalStack 中央仲裁（面板内禁自建 Esc 轮询 / 禁关栈顶）
            Assert.False(HasEscPolling(code), "面板不得自建 Esc 轮询");
            Assert.DoesNotContain("CloseTop(", code, StringComparison.Ordinal);
            Assert.DoesNotContain("TryCloseTopOnEscape", code, StringComparison.Ordinal);
            Assert.True(HasModalOpen(code), "面板必须调 UiModalStack.Open(ModalId, Hide) 入栈");
            // 内层浮层经全局 Esc 预处理器优先收自身（注册工坊的链式处理器，由它尾链本面板）
            Assert.Contains("UiModalStack.RegisterEscPreHandler(SkillForgePanel.ConsumeDropdownEscape)", code, StringComparison.Ordinal);
            Assert.Contains("public static bool ConsumeEscPreHandler()", code, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 四、探针属性
        // ============================================================================================

        [Fact]
        public void SourceLock04_ProbePropertiesExist()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Contains("public GameObject ProbeRoot {", code, StringComparison.Ordinal);
            Assert.Contains("public bool ProbeBuilt {", code, StringComparison.Ordinal);
            Assert.Contains("public bool ProbeShown {", code, StringComparison.Ordinal);
            Assert.Contains("public Canvas ProbeCanvas {", code, StringComparison.Ordinal);
            Assert.Contains("public static GameObject ProbePickerRoot {", code, StringComparison.Ordinal);
            Assert.Contains("public static Canvas ProbePickerCanvas", code, StringComparison.Ordinal);
            Assert.Contains("public static bool ProbePickerShown", code, StringComparison.Ordinal);
            Assert.Contains("public static GameObject ProbeWarnRoot {", code, StringComparison.Ordinal);
            Assert.Contains("public static Canvas ProbeWarnCanvas", code, StringComparison.Ordinal);
            Assert.Contains("public static bool ProbeWarnShown", code, StringComparison.Ordinal);
            Assert.Contains("public static Button ProbeElement(string key)", code, StringComparison.Ordinal);
            Assert.Contains("public static RectTransform ProbeElementRect(string key)", code, StringComparison.Ordinal);
            Assert.Contains("public static int ProbeFamilyCount(string family)", code, StringComparison.Ordinal);
            // 探针访问器禁写状态（纯读契约）：方法体内不得出现赋值给宿主字段（简易面）
            string elementBody = SourceLockKit.ExtractMethodBody(code, "public static Button ProbeElement(string key)");
            Assert.DoesNotContain(".text =", elementBody, StringComparison.Ordinal);
            Assert.DoesNotContain("SetActive(", elementBody, StringComparison.Ordinal);
            Assert.DoesNotContain(".interactable =", elementBody, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 五、入口接线（Q1 = A：角色页技能子页签右上第 4 颗按钮）
        // ============================================================================================

        [Fact]
        public void SourceLock05_EntryWiring()
        {
            string host = ReadSource("src", "CraftingTabHost.cs");
            Assert.Contains("GrowthRoutePanel.BuildEntry(_viewSkills)", host, StringComparison.Ordinal);

            string code = StripComments(ReadSource("src", PanelFile));
            string entry = SourceLockKit.ExtractMethodBody(code, "public static void BuildEntry(RectTransform skillsView)");
            Assert.Contains("DdUiKit.NativeTab(skillsView, \"GrowthRouteEntry\", \"成长路线\"", entry, StringComparison.Ordinal);
            Assert.Contains("btn.onClick.AddListener(Open)", entry, StringComparison.Ordinal);
            Assert.Contains("s_entryBtn = btn;", entry, StringComparison.Ordinal);

            string ddl = ReadSource("src", "DouluoDalu.cs");
            Assert.Contains("goGr.AddComponent<GrowthRoutePanel>()", ddl, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 六、退世界 / 背包隐藏关窗契约
        // ============================================================================================

        [Fact]
        public void SourceLock06_ExitWorldAndInventoryHiddenClosePanel()
        {
            string host = ReadSource("src", "CraftingTabHost.cs");
            string hidden = SourceLockKit.ExtractMethodBody(host, "public void OnInventoryHidden()");
            Assert.Contains("GrowthRoutePanel.HideIfOpen()", hidden, StringComparison.Ordinal);

            string ddl = ReadSource("src", "DouluoDalu.cs");
            int inWorld = ddl.IndexOf("bool inWorld = ZNetScene.instance != null && Hud.instance != null;", StringComparison.Ordinal);
            Assert.True(inWorld >= 0, "退世界判据锚点缺失");
            int clear = ddl.IndexOf("UiModalStack.Clear();", inWorld, StringComparison.Ordinal);
            Assert.True(clear > inWorld, "UiModalStack.Clear 锚点缺失");
            string block = ddl.Substring(inWorld, clear - inWorld);
            Assert.Contains("GrowthRoutePanel.HideIfOpen();", block, StringComparison.Ordinal);

            string code = StripComments(ReadSource("src", PanelFile));
            string hideIfOpen = SourceLockKit.ExtractMethodBody(code, "public static void HideIfOpen()");
            Assert.Contains("inst.Hide()", hideIfOpen, StringComparison.Ordinal);
            Assert.Contains("inst.shown", hideIfOpen, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 七、探针目录与宿主分派认识 growth
        // ============================================================================================

        [Fact]
        public void SourceLock07_ProbeCatalogAndHostDispatchKnowGrowth()
        {
            string catalog = ReadSource("src", "Core", "UiProbeCatalog.cs");
            Assert.Contains("new UiProbePanelSpec(\"growth\",", catalog, StringComparison.Ordinal);
            Assert.Contains("new UiProbePanelSpec(\"growth\",              UiProbePanelKind.Modal,     \"GrowthRoute\",            \"GrowthRoutePanel\"", catalog, StringComparison.Ordinal);
            Assert.Contains("new UiProbePanelSpec(\"growth.picker\",", catalog, StringComparison.Ordinal);
            Assert.Contains("new UiProbePanelSpec(\"growth.warn\",", catalog, StringComparison.Ordinal);

            string console = ReadSource("src", "ConsoleCommands.cs");
            string facts = SourceLockKit.ExtractMethodBody(console, "private static UiProbePanelFacts CollectPanelFacts(");
            Assert.Contains("case \"growth\":", facts, StringComparison.Ordinal);
            Assert.Contains("case \"growth.picker\":", facts, StringComparison.Ordinal);
            Assert.Contains("case \"growth.warn\":", facts, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePanel.Instance", facts, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePanel.ProbePickerShown", facts, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePanel.ProbeWarnShown", facts, StringComparison.Ordinal);

            string access = SourceLockKit.ExtractMethodBody(console, "private static UiProbeElementAccess ResolveElementAccess(");
            Assert.Contains("GrowthRoutePanel.ProbeElement(elementKey)", access, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePanel.ProbeElementRect(elementKey)", access, StringComparison.Ordinal);
            Assert.Contains("case \"charsheet.entry.growth\":", access, StringComparison.Ordinal);

            string family = SourceLockKit.ExtractMethodBody(console, "private static int ProbeHostFamilyCount(string panelKey, string family)");
            Assert.Contains("GrowthRoutePanel.ProbeFamilyCount(family)", family, StringComparison.Ordinal);

            string featureOff = SourceLockKit.ExtractMethodBody(console, "private static bool ComputeFeatureOff(UiProbeElementSpec element)");
            Assert.Contains("case \"growth.picker\":", featureOff, StringComparison.Ordinal);
            Assert.Contains("case \"growth.warn\":", featureOff, StringComparison.Ordinal);

            string cond = SourceLockKit.ExtractMethodBody(console, "private static void ComputeConditionalHiddenPanel(");
            Assert.Contains("GrowthRoutePanel.ProbePickerShown", cond, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePanel.ProbeWarnShown", cond, StringComparison.Ordinal);
            Assert.Contains("\"overlay_closed\"", cond, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 八、变异自证（锁自称 ≠ 锁有效）
        // ============================================================================================

        [Fact]
        public void SourceLock08_MutationsAreCaught()
        {
            string code = StripComments(ReadSource("src", PanelFile));

            // 先确认原文本全绿（下面变异自证都是以「同一个判据」去量变异后的文本）
            Assert.Empty(FormulaHits(code));
            Assert.False(HasProfileStoreAccess(code));
            Assert.False(HasEscPolling(code));
            Assert.True(HasModalOpen(code));

            // M1：在面板里自算环系数公式形状（两种形状：转调单源 / 手写 log10 曲线）
            Assert.NotEmpty(FormulaHits(code + "\nfloat c = ArchetypeRules.RingYearCoefficient(764f);"));
            Assert.NotEmpty(FormulaHits(code + "\nfloat m = 1f + (float)Math.Log10(764.0 / 10.0) * 0.15f;"));
            Assert.DoesNotContain("ArchetypeRules.RingYearCoefficient(", code, StringComparison.Ordinal);

            // M2：真变异 —— 往 Update() 里插一行直摸世界档案；SourceLock02 用的那个判据必须判红
            string m2 = WithStatementInUpdate(code,
                "WorldProfileStore.FindProfile(\"k\").Growth[WorldProfileGrowthKeys.KeyRoute] = \"x\";");
            Assert.NotEqual(code, m2);
            Assert.True(HasProfileStoreAccess(m2));

            // M3：真变异 —— 往 Update() 里插一行自建 Esc 轮询；SourceLock03 的判据必须判红
            string m3 = WithStatementInUpdate(code, "if (Input.GetKeyDown(KeyCode.Escape)) Hide();");
            Assert.NotEqual(code, m3);
            Assert.True(HasEscPolling(m3));

            // M4：真变异 —— 把模态入栈调用换成另一个真实调用（Close），入栈判据必须判红
            string m4 = code.Replace("UiModalStack.Open(ModalId, Hide)", "UiModalStack.Close(ModalId)");
            Assert.NotEqual(code, m4);
            Assert.False(HasModalOpen(m4));
        }

        // ============================================================================================
        // 九、B5 审核修复锁（M2 / M3 / m4 / m5 / m6 / m7 / m9）
        // ============================================================================================

        [Fact]
        public void SourceLock09_PresetSave_GoesThroughPickerAndClearPort_NoSilentOverwrite()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            string savePreset = SourceLockKit.ExtractMethodBody(code, "private void OnSavePresetClick()");
            // B5 · M3/m5：不再自选空位 / 不再 6 位满静默覆盖 1 / 不再顺手提交脏草稿；只弹选择浮层
            Assert.Contains("OpenPresetPicker();", savePreset);
            Assert.DoesNotContain("TrySaveRoute(", savePreset);
            Assert.DoesNotContain("target = 1", savePreset);
            Assert.DoesNotContain("TrySaveCurrentRouteAsPreset(", savePreset);

            string pick = SourceLockKit.ExtractMethodBody(code, "private void OnPresetPickRowClicked(int index)");
            Assert.Contains("GrowthRouteRuntime.PresetAt(soul, index)", pick);
            Assert.Contains("presetPickConfirmIndex != index", pick);
            Assert.Contains("GrowthRouteRuntime.TrySaveSlotsAsPreset(soul, index, draftSlots, out message)", pick);
            Assert.DoesNotContain("TrySaveRoute(", pick);

            // 删除单个预设入口（接上既有 TryClearPreset；B4 时零调用方）
            string clear = SourceLockKit.ExtractMethodBody(code, "private void OnPresetPickClearClicked(int index)");
            Assert.Contains("GrowthRouteRuntime.TryClearPreset(soul, index, out message)", clear);
        }

        [Fact]
        public void SourceLock10_MismatchDialogRowsGrow_WithCoreHeightSingleSource()
        {
            string code = StripComments(ReadSource("src", PanelFile));
            string fill = SourceLockKit.ExtractMethodBody(code, "private void FillWarnDialog(GrowthMismatchDialog d)");
            Assert.Contains("GrowthRoutePreviewRules.MismatchRowsHeight(", fill);
            Assert.Contains("warnPanel.sizeDelta = new Vector2(WarnW, WarnH + extra)", fill);
            Assert.Contains("warnFootnoteText.rectTransform.anchoredPosition = new Vector2(20f, WarnFootnoteY - extra)", fill);
            Assert.Contains("warnLowToHighText.rectTransform.anchoredPosition = new Vector2(20f, WarnLowHintY - extra)", fill);
            Assert.Contains("warnAfterText.rectTransform.anchoredPosition = new Vector2(20f, WarnAfterY - extra)", fill);
            Assert.Contains("warnConfirmRect.anchoredPosition = new Vector2(-140f, WarnButtonY - extra)", fill);

            string build = SourceLockKit.ExtractMethodBody(code, "private void BuildWarnCanvas()");
            Assert.DoesNotContain("150f", build);   // 行区高度不再写死
            Assert.Contains("GrowthRoutePreviewRules.MismatchRowsBaseHeight", build);

            // ---- B6 · N1 / N10 ----
            // N1：木底 Bg / 边框 Border 必须跟 WarnPanel 一起长高（中心锚固定尺寸子节点不会自动跟随）
            Assert.True(ResizesWoodBacking(fill), "弹窗加高未同步木底 Bg / 边框 Border（顶锚内容会浮出木框）");
            // N10：行距转调 Core 单源 MismatchRowPitch，面板不得再写裸 24f
            Assert.True(UsesCoreRowPitch(fill), "弹窗行距未转调 Core 单源 MismatchRowPitch");
            Assert.DoesNotContain("y -= 24f", fill);
            // 真变异：Bg 同步行改回固定面板高 ⇒ 判据判红
            string mNoBg = fill.Replace("warnBg.sizeDelta = new Vector2(WarnW, WarnH + extra)",
                "warnBg.sizeDelta = new Vector2(WarnW, WarnH)");
            Assert.NotEqual(fill, mNoBg);
            Assert.False(ResizesWoodBacking(mNoBg));
            // 真变异：行距改回裸 24f ⇒ 判据判红
            string mPitch = fill.Replace("y -= GrowthRoutePreviewRules.MismatchRowPitch", "y -= 24f");
            Assert.NotEqual(fill, mPitch);
            Assert.False(UsesCoreRowPitch(mPitch));
        }

        [Fact]
        public void SourceLock11_LayoutGeometry_ToastTierLegendAndNoColumnOverlap()
        {
            string raw = ReadSource("src", PanelFile);
            float previewX = ReadFloatConst(raw, "PickerPreviewX");
            float previewW = ReadFloatConst(raw, "PickerPreviewW");
            float statusW = ReadFloatConst(raw, "PickerStatusW");
            float rowW = ReadFloatConst(raw, "PickerRowW");
            // m7：预览列右边界 ≤ 状态列左界（状态列贴右、宽 170、右边距 10）
            Assert.True(previewX + previewW <= rowW - 10f - statusW,
                "选技行预览列与状态列重叠：" + (previewX + previewW) + " > " + (rowW - 10f - statusW));

            string code = StripComments(raw);
            Assert.Contains("PickerRowPreviewMaxItems", code);            // m7：最多 2 项 + 「…等 N 项」
            Assert.Contains("…等 ", code);
            Assert.Contains("persistNoteText.gameObject.SetActive(!toastAlive)", code);   // m4：toast 与小字互斥
            Assert.Contains("new GameObject(\"TierHeader\"", code);       // B13：段头改根节点自带 Image 底（满宽左标题右提示）
            Assert.Contains("ColTierCurrentBg", code);
            Assert.Contains("TierTriangleExpanded", code);                // n1：保留 ASCII `v `/`> `（D20 禁代码态 ▾/▸）
            Assert.Contains("TierTriangleCollapsed", code);
            Assert.Contains("LegendLine3", code);                         // m9：图例第三行（按吸收环序绑定）
            Assert.Contains("LegendLine1 + \"\\n\" + LegendLine2 + \"\\n\" + LegendLine3", code);

            // ---- B6 · N3 / N5 ----
            // N3：PickerRowW 必须真接线（选技行 30f / 段头 28f 都读它，不得硬编码 900f ⇒ 锁量真值）
            Assert.True(RowWidthUsesPickerRowW(code), "选技行 / 段头宽度未接常量 PickerRowW（硬编码 900f 与锁读常量双源）");
            // N5：玩家可见图例第三行逐字锁（错字「授与」不得回潮）
            Assert.True(LegendLine3LiteralIsCorrect(code), "LegendLine3 逐字文案不符（应作「授予仍落最小空位」）");
            Assert.Contains("路线按吸收环序绑定", code);
            // 真变异：行宽改回 600f（旧双源形状）⇒ 判据判红
            string mRowW = code.Replace("new Vector2(PickerRowW, 30f)", "new Vector2(600f, 30f)");
            Assert.NotEqual(code, mRowW);
            Assert.False(RowWidthUsesPickerRowW(mRowW));
            // 真变异：错字回潮 ⇒ 判据判红
            string mTypo = code.Replace("授予仍落最小空位", "授与仍落最小空位");
            Assert.NotEqual(code, mTypo);
            Assert.False(LegendLine3LiteralIsCorrect(mTypo));
        }

        [Fact]
        public void SourceLock12_GlassButtonLabelLookup_GoesThroughDdUiKitSingleSource()
        {
            // B6 · N2：DdUiKit.NewGlassButton 把 Button 挂在子节点 Bg 上、Label 是 Bg 的兄弟
            // ⇒ btn.GetComponentInChildren<TMP_Text>() 只搜 Bg 自身与后代、恒 null。
            // 标签查找一律走 DdUiKit.GlassButtonLabel / SetGlassButtonLabel（root.Find("Label")）。
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.False(HasChildLabelLookup(code), "GrowthRoutePanel 仍用 GetComponentInChildren<TMP_Text>() 找玻璃按钮标签（恒 null）");
            Assert.Contains("DdUiKit.SetGlassButtonLabel(btn, text)", code);
            Assert.Contains("DdUiKit.GlassButtonLabel(btn)", code);

            string kit = StripComments(ReadSource("src", "DdUiKit.cs"));
            string lookup = SourceLockKit.ExtractMethodBody(kit, "public static TMP_Text GlassButtonLabel(Button btn)");
            Assert.Contains("btn.transform.parent", lookup);
            Assert.Contains("root.Find(\"Label\")", lookup);
            Assert.False(HasChildLabelLookup(lookup));
            string setter = SourceLockKit.ExtractMethodBody(kit, "public static void SetGlassButtonLabel(Button btn, string text)");
            Assert.Contains("GlassButtonLabel(btn)", setter);
            Assert.Contains("label.text = text ?? \"\"", setter);

            // 真变异 1：面板 SetButtonLabel 改回旧写法 ⇒ 判据判红
            string setBody = SourceLockKit.ExtractMethodBody(code, "private static void SetButtonLabel(Button btn, string text)");
            string mPanel = setBody.Replace("DdUiKit.SetGlassButtonLabel(btn, text);",
                "TMP_Text label = btn.GetComponentInChildren<TMP_Text>();\n            if (label != null) label.text = text ?? \"\";");
            Assert.NotEqual(setBody, mPanel);
            Assert.True(HasChildLabelLookup(mPanel));

            // 真变异 2：DdUiKit 助手改回「只搜 Button 后代」⇒ 判据判红
            string mKit = lookup.Replace("return labelTr != null ? labelTr.GetComponent<TMP_Text>() : null;",
                "return btn.GetComponentInChildren<TMP_Text>();");
            Assert.NotEqual(lookup, mKit);
            Assert.True(HasChildLabelLookup(mKit));

            // 真变异 3：预设条当前号查找改回旧写法 ⇒ 判据判红
            string presetBody = SourceLockKit.ExtractMethodBody(code, "private void RefreshPresetBar(SoulState soul, bool awakened)");
            Assert.Contains("DdUiKit.GlassButtonLabel(b)", presetBody);
            string mTier = presetBody.Replace("DdUiKit.GlassButtonLabel(b)", "b.GetComponentInChildren<TMP_Text>()");
            Assert.NotEqual(presetBody, mTier);
            Assert.True(HasChildLabelLookup(mTier));
        }

        [Fact]
        public void SourceLock13_PresetPickProbesAndConditionalHiddenEvidence_Wired()
        {
            // B7 · T4/N11（2026-12-23）：保存到预设浮层 13 交互件进探针目录 + 条件隐藏证据支（overlay_closed / preset_clear_hidden）。
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.Contains("public static bool ProbePresetPickShown", code, StringComparison.Ordinal);
            Assert.Contains("public static bool ProbePresetPickClearHidden(int index)", code, StringComparison.Ordinal);
            string probe = SourceLockKit.ExtractMethodBody(code, "public static Button ProbeElement(string key)");
            Assert.Contains("case \"growth.presetpick.cancel\":", probe, StringComparison.Ordinal);
            for (int i = 1; i <= 6; i++)
            {
                Assert.Contains("case \"growth.presetpick.row" + i + "\":", probe, StringComparison.Ordinal);
                Assert.Contains("case \"growth.presetpick.clear" + i + "\":", probe, StringComparison.Ordinal);
            }
            // 清除钮隐藏证据与 RefreshPresetPicker 的 show 同谓词（占用 && !只读 ⇒ 空位/只读才隐藏）
            string clearHidden = SourceLockKit.ExtractMethodBody(code, "public static bool ProbePresetPickClearHidden(int index)");
            Assert.Contains("i.readOnly", clearHidden, StringComparison.Ordinal);
            Assert.Contains("GrowthRouteRules.IsEmptyPreset(preset)", clearHidden, StringComparison.Ordinal);

            string console = ReadSource("src", "ConsoleCommands.cs");
            string condPanel = SourceLockKit.ExtractMethodBody(console, "private static void ComputeConditionalHiddenPanel(");
            Assert.Contains("GrowthRoutePanel.ProbePresetPickShown", condPanel, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePanel.ProbePresetPickClearHidden(clearIndex)", condPanel, StringComparison.Ordinal);
            Assert.Contains("cond = \"preset_clear_hidden\";", condPanel, StringComparison.Ordinal);
            string featureOff = SourceLockKit.ExtractMethodBody(console, "private static bool ComputeFeatureOff(");
            Assert.Contains("section, \"presetpick\"", featureOff, StringComparison.Ordinal);
            Assert.Contains("GrowthRoutePanel.ProbePresetPickShown", featureOff, StringComparison.Ordinal);

            // 真变异：拿掉清除钮隐藏证据（只留 overlay_closed）⇒ 锁必红
            string mutated = SourceLockKit.StripComments(condPanel).Replace("&& GrowthRoutePanel.ProbePresetPickClearHidden(clearIndex))", ")");
            Assert.NotEqual(SourceLockKit.StripComments(condPanel), mutated);
            Assert.DoesNotContain("ProbePresetPickClearHidden", mutated, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock14_GlassButtonShown_GoesThroughDdUiKitSingleSource()
        {
            // B8 后修（2026-12-23 端内截图）：NewGlassButton 把 Button 挂在子节点 Bg 上、Label 是 Bg 的兄弟
            // ⇒ ClearBtn.gameObject.SetActive(false) 只藏 Bg，「×」字仍留在屏上（空槽 / 第 7 槽 / 预设浮层空位都显示 ×）。
            // 显隐一律走 DdUiKit.SetGlassButtonShown（root = btn.transform.parent）。
            string code = StripComments(ReadSource("src", PanelFile));
            Assert.False(HasRawGlassButtonSetActive(code), "GrowthRoutePanel 仍对玻璃按钮本体调 .gameObject.SetActive（只藏 Bg、Label 残留）");
            Assert.Contains("DdUiKit.SetGlassButtonShown(row.ClearBtn, false)", code, StringComparison.Ordinal);
            Assert.Contains("DdUiKit.SetGlassButtonShown(row.ClearBtn, showClear)", code, StringComparison.Ordinal);
            Assert.Contains("DdUiKit.SetGlassButtonShown(clear, show)", code, StringComparison.Ordinal);

            string kit = StripComments(ReadSource("src", "DdUiKit.cs"));
            string shown = SourceLockKit.ExtractMethodBody(kit, "public static void SetGlassButtonShown(Button btn, bool on)");
            Assert.True(GlassButtonShownHidesRoot(shown), "SetGlassButtonShown 必须对 btn.transform.parent 的整控件 SetActive");

            // 真变异 1：面板第 7 槽改回旧写法 ⇒ 判据判红
            string mPanel = code.Replace("DdUiKit.SetGlassButtonShown(row.ClearBtn, false);", "row.ClearBtn.gameObject.SetActive(false);");
            Assert.NotEqual(code, mPanel);
            Assert.True(HasRawGlassButtonSetActive(mPanel));

            // 真变异 2：预设浮层清除钮改回旧写法 ⇒ 判据判红
            string mClear = code.Replace("DdUiKit.SetGlassButtonShown(clear, show);", "clear.gameObject.SetActive(show);");
            Assert.NotEqual(code, mClear);
            Assert.True(HasRawGlassButtonSetActive(mClear));

            // 真变异 3：DdUiKit 助手改成只藏 Button 自己（Bg）⇒ 判据判红
            string mKit = shown.Replace("Transform root = btn.transform.parent;", "Transform root = btn.transform;");
            Assert.NotEqual(shown, mKit);
            Assert.False(GlassButtonShownHidesRoot(mKit));
        }

        [Fact]
        public void SourceLock15_TierHeaderLayoutElement_OnRootNotBg()
        {
            // B12 · 2026-12-23（尘端内截图：段头错位/重叠、第 9 档大横条）→ B13 · 2026-12-23（尘端内反馈「段头比技能行窄」）：
            // 段头根节点必须是 pickerContent 的直接子节点（VerticalLayoutGroup 只读直接子节点的 preferredHeight），
            // LayoutElement 挂根节点、pickerTierHeaders 存根节点（滚动定位也读根节点的 anchoredPosition）。不得再用
            // NewGlassButton 的固定尺寸 Bg 子节点（Root 被撑满宽时 Bg 仍停 PickerRowW 宽 ⇒ 段头比行窄）。
            string code = StripComments(ReadSource("src", PanelFile));
            string tier = SourceLockKit.ExtractMethodBody(code,
                "private void BuildTierHeader(int tier, int count, bool expanded, int targetBonus, SoulState soul)");
            Assert.Contains("var go = new GameObject(\"TierHeader\", typeof(RectTransform), typeof(Image), typeof(LayoutElement));", tier, StringComparison.Ordinal);
            Assert.Contains("rt.SetParent(pickerContent, false);", tier, StringComparison.Ordinal);
            Assert.Contains("le.preferredHeight = 28f;", tier, StringComparison.Ordinal);
            Assert.Contains("pickerTierHeaders[tier] = rt;", tier, StringComparison.Ordinal);
            Assert.DoesNotContain("NewGlassButton(pickerContent", tier, StringComparison.Ordinal);

            // 真变异：改回旧写法（pickerTierHeaders 存 Root 之外的节点）⇒ 判据判红
            string mTier = SourceLockKit.StripComments(tier).Replace(
                "pickerTierHeaders[tier] = rt;",
                "pickerTierHeaders[tier] = btn.transform.parent as RectTransform;");
            Assert.NotEqual(SourceLockKit.StripComments(tier), mTier);
            Assert.DoesNotContain("pickerTierHeaders[tier] = rt;", mTier, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock16_PickerAndWarnBottomButtonPairs_HaveGap()
        {
            // B13 · 2026-12-23（尘端内截图：底部 [取消][确认放入] / [取消][仍要放入] 贴在一起）：成对按钮间必须留
            // ~12~16px 间隙。选技底部两钮都是 NewGlassButton 的 tr 锚（pivot=右上角）⇒ 取消右缘 = -206、确认左缘 = -192
            // （间隙 14）；年份弹窗取消右缘 = -280、确认左缘 = -266（间隙 14）。
            string code = StripComments(ReadSource("src", PanelFile));
            // B20（2026-12-23 尘改口径）：面板回 720 ⇒ 底部两钮回 B13 原位 y -644（B19 曾随 840 面板下移到 -756）
            Assert.Contains("new Vector2(-206f, -644f)", code, StringComparison.Ordinal);   // btnPickerCancel
            Assert.Contains("new Vector2(-64f, -644f)", code, StringComparison.Ordinal);    // btnPickerConfirm
            Assert.Contains("new Vector2(-280f, WarnButtonY)", code, StringComparison.Ordinal);          // btnWarnCancel（构建）
            Assert.Contains("new Vector2(-280f, WarnButtonY - extra)", code, StringComparison.Ordinal);  // btnWarnCancel（撑高时）
            Assert.Contains("new Vector2(-140f, WarnButtonY - extra)", code, StringComparison.Ordinal);   // btnWarnConfirm

            // 真变异：选技取消右移回贴值 ⇒ 判据判红
            string m = code.Replace("new Vector2(-206f, -644f)", "new Vector2(-176f, -644f)");
            Assert.NotEqual(code, m);
            Assert.DoesNotContain("new Vector2(-206f, -644f)", m, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock17_HeaderBarAlignedToContent_ControlsCenteredOnBarMidline()
        {
            // B30（2026-12-23 尘真机反馈）：顶栏深色条不再内缩 10「挂中间」——左右与面板内容区对齐
            // （Hint 左 16 / PersistNote 右 −16 / Legend 16~PanelW−32 同一内边）；栏内标题 / 武魂 chip /
            // 保存 / 保存到预设 / × 全部落在同一垂直中线 = 条中线（8 + 38/2 = 27）；控件高统一 28；
            // 左右内边距对称（左 16 == 右 16）、按钮间距 8、标题框与 chip 不重叠。
            string raw = ReadSource("src", PanelFile);
            float panelW = ReadFloatConst(raw, "PanelW");
            string code = StripComments(raw);
            string header = SourceLockKit.ExtractMethodBody(code, "private void BuildHeader()");

            Assert.True(HeaderGeometryOk(header, panelW),
                "成长路线顶栏几何不符 B30 口径（条与内容左右对齐 + 控件垂直居中 + 左右内边距对称）");
            // 左侧参照系：底部图例（BuildFooter，不在 BuildHeader 内）同样以 16 为左右内边（宽 PanelW−32）
            Assert.Contains("new Vector2(16f, 40f), new Vector2(PanelW - 32f, 58f)", code, StringComparison.Ordinal);

            // 真变异 1：条缩回 10「挂中间」⇒ 判据判红
            string m1 = header.Replace("const float barX = 16f;", "const float barX = 10f;");
            Assert.NotEqual(header, m1);
            Assert.False(HeaderGeometryOk(m1, panelW));
            // 真变异 2：控件顶距退回 -10（中线 24 ≠ 条中线 27）⇒ 判据判红
            string m2 = header.Replace("const float ctlY = -13f;", "const float ctlY = -10f;");
            Assert.NotEqual(header, m2);
            Assert.False(HeaderGeometryOk(m2, panelW));
            // 真变异 3：chip 高退回 26（与按钮高 28 不一致）⇒ 判据判红
            string m3 = header.Replace("const float ctlH = 28f;", "const float ctlH = 26f;");
            Assert.NotEqual(header, m3);
            Assert.False(HeaderGeometryOk(m3, panelW));
            // 真变异 4：右侧内边距丢掉（× 贴到条右缘）⇒ 判据判红
            string m4 = header.Replace("const float closeRight = barX + padX;", "const float closeRight = barX;");
            Assert.NotEqual(header, m4);
            Assert.False(HeaderGeometryOk(m4, panelW));
            // 真变异 5：标题框与 chip 重叠（chip 左缘 < 标题右缘）⇒ 判据判红
            string m5 = header.Replace("const float chipGap = 12f;", "const float chipGap = -4f;");
            Assert.NotEqual(header, m5);
            Assert.False(HeaderGeometryOk(m5, panelW));
            // 真变异 6：按钮间距改 4（不再统一 8）⇒ 判据判红
            string m6 = header.Replace("const float btnGap = 8f;", "const float btnGap = 4f;");
            Assert.NotEqual(header, m6);
            Assert.False(HeaderGeometryOk(m6, panelW));
            // 真变异 7：右侧按钮间距公式破掉（不再从 btnGap 推）⇒ 判据判红
            string m7 = header.Replace("const float saveRight = presetRight + presetW + btnGap;", "const float saveRight = presetRight + presetW + 4f;");
            Assert.NotEqual(header, m7);
            Assert.False(HeaderGeometryOk(m7, panelW));
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        /// <summary>B30：读 BuildHeader 内的局部布局常量（<c>const float name = 12f;</c>）。</summary>
        private static bool LocalFloatConst(string body, string name, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(body)) return false;
            var m = System.Text.RegularExpressions.Regex.Match(body,
                @"const float " + System.Text.RegularExpressions.Regex.Escape(name) + @" = ([-0-9.]+)f;");
            if (!m.Success) return false;
            return float.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// B30 判据本体（正式锁与变异自证共用）：顶栏几何不变式。
        /// ① 条左右与面板内容同边（Hint 左 16 / Legend 16~PanelW−32 / PersistNote 右 −16）；
        /// ② 标题 / chip / 三按钮同一垂直中线 = 条中线（控件高统一 28、上下留白对称）；
        /// ③ 左右内边距对称（closeRight − barX == padX）、按钮间距 8、标题框与 chip 不重叠。
        /// </summary>
        private static bool HeaderGeometryOk(string header, float panelW)
        {
            if (string.IsNullOrEmpty(header)) return false;
            float barX, barY, barH, ctlY, ctlH, padX, titleW, chipW, chipGap;
            float closeW, presetW, saveW, btnGap;
            if (!LocalFloatConst(header, "barX", out barX)
                || !LocalFloatConst(header, "barY", out barY)
                || !LocalFloatConst(header, "barH", out barH)
                || !LocalFloatConst(header, "ctlY", out ctlY)
                || !LocalFloatConst(header, "ctlH", out ctlH)
                || !LocalFloatConst(header, "padX", out padX)
                || !LocalFloatConst(header, "titleW", out titleW)
                || !LocalFloatConst(header, "chipW", out chipW)
                || !LocalFloatConst(header, "chipGap", out chipGap)
                || !LocalFloatConst(header, "closeW", out closeW)
                || !LocalFloatConst(header, "presetW", out presetW)
                || !LocalFloatConst(header, "saveW", out saveW)
                || !LocalFloatConst(header, "btnGap", out btnGap))
                return false;

            // 结构接线：条 / 标题 / chip / 三按钮 / 右侧按钮 offset 推导式必须真引用这些常量（挡「只改常量没接线」的假绿）
            string[] wired =
            {
                "const float closeRight = barX + padX;",
                "const float presetRight = closeRight + closeW + btnGap;",
                "const float saveRight = presetRight + presetW + btnGap;",
                "titleBar.anchoredPosition = new Vector2(barX, barY);",
                "titleBar.sizeDelta = new Vector2(PanelW - barX * 2f, barH);",
                "\"TitleBarBorder\", tl, tl, tl, new Vector2(barX, barY), new Vector2(PanelW - barX * 2f, barH)",
                "titleText = DdUiKit.NewText(panel, \"Title\", tl, tl, new Vector2(barX + padX, ctlY), new Vector2(titleW, ctlH), 20,",
                "float chipX = barX + padX + titleW + chipGap;",
                "chipBg.anchoredPosition = new Vector2(chipX, ctlY);",
                "chipBg.sizeDelta = new Vector2(chipW, ctlH);",
                "\"WuhunChipBorder\", tl, tl, tl, new Vector2(chipX, ctlY), new Vector2(chipW, ctlH)",
                "wuhunChipText = DdUiKit.NewText(panel, \"WuhunChip\", tl, tl, new Vector2(chipX + 12f, ctlY), new Vector2(300f, ctlH), 13,",
                "btnClose = DdUiKit.NewGlassButton(panel, \"BtnClose\", tr, tr, tr, new Vector2(-closeRight, ctlY), new Vector2(closeW, ctlH)",
                "btnSavePreset = DdUiKit.NewGlassButton(panel, \"BtnSavePreset\", tr, tr, tr, new Vector2(-presetRight, ctlY), new Vector2(presetW, ctlH)",
                "btnSave = DdUiKit.NewGlassButton(panel, \"BtnSave\", tr, tr, tr, new Vector2(-saveRight, ctlY), new Vector2(saveW, ctlH)",
            };
            for (int i = 0; i < wired.Length; i++)
            {
                if (header.IndexOf(wired[i], StringComparison.Ordinal) < 0) return false;
            }
            // 右侧按钮 offset 推导式已逐字锁 ⇒ 此处按同一算式取值
            float closeRight = barX + padX;
            float presetRight = closeRight + closeW + btnGap;
            float saveRight = presetRight + presetW + btnGap;

            const float eps = 0.001f;

            // ① 条左右与面板内容区对齐（内容内边 16：Hint 左 16 / PersistNote 右 −16；Legend 同内边见调用处断言）
            if (header.IndexOf("DdUiKit.NewText(panel, \"Hint\", tl, tl, new Vector2(16f, -48f)", StringComparison.Ordinal) < 0) return false;
            if (header.IndexOf("DdUiKit.NewText(panel, \"PersistNote\", tr, tr, new Vector2(-16f, -48f)", StringComparison.Ordinal) < 0) return false;
            if (Math.Abs(barX - 16f) > eps) return false;
            if (barX * 2f >= panelW) return false;

            // ② 同一垂直中线：条中线 (barY − barH/2) == 控件中线 (ctlY − ctlH/2)；控件高统一 28
            float barCenter = barY - barH / 2f;
            float ctlCenter = ctlY - ctlH / 2f;
            if (Math.Abs(barCenter - ctlCenter) > eps) return false;
            if (Math.Abs(ctlH - 28f) > eps) return false;
            if (Math.Abs(barH - 38f) > eps) return false;
            if (ctlY > barY || ctlY - ctlH < barY - barH) return false;   // 控件完全落在条内（上下留白对称）
            if (Math.Abs((barY - ctlY) - ((ctlY - ctlH) - (barY - barH))) > eps) return false;

            // ③ 左右内边距对称 + 按钮间距统一 8 + 标题与 chip 不重叠
            if (Math.Abs(padX - 16f) > eps) return false;
            if (Math.Abs(btnGap - 8f) > eps) return false;
            if (Math.Abs((closeRight - barX) - padX) > eps) return false;
            if (Math.Abs((presetRight - closeRight) - (closeW + btnGap)) > eps) return false;
            if (Math.Abs((saveRight - presetRight) - (presetW + btnGap)) > eps) return false;
            float titleRight = barX + padX + titleW;
            float chipLeft = barX + padX + titleW + chipGap;
            if (chipGap < 8f - eps) return false;
            if (chipLeft - titleRight < 8f - eps) return false;
            float saveLeft = panelW - saveRight - saveW;
            if (saveLeft - (chipLeft + chipW) < 8f - eps) return false;
            return true;
        }

        /// <summary>UI 层出现这些字样即为「第二份公式」（环系数 / 质量层 / 对数公式形状）。</summary>
        private static readonly string[] FormulaMarkers =
        {
            "RingYearCoefficient(", "RingYearMultiplier(", "ValueMultiplier(", "RangeMultiplier(",
            "Math.Log10", "Math.Pow", "Math.Log(", "ArchetypeRules.", "SkillRingQualityRules.",
        };

        private static List<string> FormulaHits(string code)
        {
            var hits = new List<string>();
            if (string.IsNullOrEmpty(code)) return hits;
            for (int i = 0; i < FormulaMarkers.Length; i++)
            {
                if (code.IndexOf(FormulaMarkers[i], StringComparison.Ordinal) >= 0) hits.Add(FormulaMarkers[i]);
            }
            return hits;
        }

        // ---- 判据本体（SourceLock02/03 与 SourceLock08 变异自证共用同一份：变异后必须判红） ----

        private static bool HasProfileStoreAccess(string code)
        {
            return code != null && code.IndexOf("WorldProfileStore", StringComparison.Ordinal) >= 0;
        }

        private static bool HasEscPolling(string code)
        {
            return code != null && code.IndexOf("KeyCode.Escape", StringComparison.Ordinal) >= 0;
        }

        private static bool HasModalOpen(string code)
        {
            return code != null && code.IndexOf("UiModalStack.Open(ModalId, Hide)", StringComparison.Ordinal) >= 0;
        }

        // ---- B6 判据本体（正式锁与变异自证共用同一把尺） ----

        /// <summary>B6 · N1：弹窗加高时木底 Bg / 边框 Border 必须与 WarnPanel 同步长高。</summary>
        private static bool ResizesWoodBacking(string fill)
        {
            return fill != null
                && fill.IndexOf("var warnBg = warnPanel.Find(\"Bg\") as RectTransform;", StringComparison.Ordinal) >= 0
                && fill.IndexOf("warnBg.sizeDelta = new Vector2(WarnW, WarnH + extra)", StringComparison.Ordinal) >= 0
                && fill.IndexOf("var warnBorder = warnPanel.Find(\"Border\") as RectTransform;", StringComparison.Ordinal) >= 0
                && fill.IndexOf("warnBorder.sizeDelta = new Vector2(WarnW + 2f, WarnH + extra + 2f)", StringComparison.Ordinal) >= 0;
        }

        /// <summary>B6 · N10：弹窗行距必须转调 Core 单源 MismatchRowPitch（不得再写裸 24f）。</summary>
        private static bool UsesCoreRowPitch(string fill)
        {
            return fill != null
                && fill.IndexOf("y -= GrowthRoutePreviewRules.MismatchRowPitch", StringComparison.Ordinal) >= 0
                && fill.IndexOf("y -= 24f", StringComparison.Ordinal) < 0;
        }

        /// <summary>B6 · N2：玻璃按钮标签查找不得走 GetComponentInChildren（Button 在 Bg 上、Label 是 Bg 的兄弟 ⇒ 恒 null）。</summary>
        private static bool HasChildLabelLookup(string code)
        {
            return code != null && code.IndexOf("GetComponentInChildren<TMP_Text>", StringComparison.Ordinal) >= 0;
        }

        /// <summary>B8 后修：对玻璃按钮本体调 .gameObject.SetActive（只藏 Bg、Label 残留）即为旧写法。</summary>
        private static bool HasRawGlassButtonSetActive(string code)
        {
            if (string.IsNullOrEmpty(code)) return false;
            return code.IndexOf("ClearBtn.gameObject.SetActive(", StringComparison.Ordinal) >= 0
                || code.IndexOf("clear.gameObject.SetActive(", StringComparison.Ordinal) >= 0;
        }

        /// <summary>B8 后修：SetGlassButtonShown 必须取 btn.transform.parent（整控件 root）并对其 SetActive。</summary>
        private static bool GlassButtonShownHidesRoot(string body)
        {
            return body != null
                && body.IndexOf("Transform root = btn.transform.parent;", StringComparison.Ordinal) >= 0
                && body.IndexOf("root.gameObject.SetActive(on);", StringComparison.Ordinal) >= 0
                && body.IndexOf("if (btn == null) return;", StringComparison.Ordinal) >= 0;
        }

        /// <summary>B6 · N3：选技行与段头宽度必须读常量 PickerRowW（不得硬编码 900f）。</summary>
        private static bool RowWidthUsesPickerRowW(string code)
        {
            return code != null
                && code.IndexOf("new Vector2(PickerRowW, 30f)", StringComparison.Ordinal) >= 0
                && code.IndexOf("new Vector2(PickerRowW, 28f)", StringComparison.Ordinal) >= 0
                && code.IndexOf("new Vector2(900f, 30f)", StringComparison.Ordinal) < 0
                && code.IndexOf("new Vector2(900f, 28f)", StringComparison.Ordinal) < 0;
        }

        /// <summary>B6 · N5：图例第三行逐字文案（错字「授与」不得回潮）。</summary>
        private static bool LegendLine3LiteralIsCorrect(string code)
        {
            return code != null
                && code.IndexOf("授予仍落最小空位）。\";", StringComparison.Ordinal) >= 0
                && code.IndexOf("授与", StringComparison.Ordinal) < 0;
        }

        /// <summary>变异工具：在 Update() 方法体首行后插一条语句（真变异，不是「加字符串再断言含它」）。</summary>
        private static string WithStatementInUpdate(string code, string statement)
        {
            const string anchor = "void Update()";
            int at = code.IndexOf(anchor, StringComparison.Ordinal);
            if (at < 0) return code;
            int brace = code.IndexOf('{', at);
            if (brace < 0) return code;
            return code.Substring(0, brace + 1) + "\n            " + statement + code.Substring(brace + 1);
        }

        private static float ReadFloatConst(string source, string name)
        {
            var m = System.Text.RegularExpressions.Regex.Match(source,
                @"private const float " + System.Text.RegularExpressions.Regex.Escape(name) + @"\s*=\s*([-0-9.]+)f;");
            Assert.True(m.Success, "找不到常量 " + name);
            return float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text.Replace("\r\n", "\n"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
