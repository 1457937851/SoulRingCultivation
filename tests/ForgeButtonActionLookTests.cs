using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊面板按钮「可点 / 不可点」配色语义统一（2026-12-19 尘拍方案 A）。
    //
    // 拍板口径（只换「哪一对色」，不动任何调色板常量）：
    //   · 可点（常态 / hover / pressed，非选中）：底 = DisabledBg（深炭）+ idle 金框 IdleFrameColor
    //     + 顶部 1px 高光 FrameHi + 字 = TabGlassIdleText（暖白）；
    //   · 不可点（Disabled）：底 = TabGlassIdle（浅灰玻璃）+ 外框同底色（无金框）+ 高光透明（隐藏）
    //     + 字 = DisabledText（淡灰）；
    //   · 「选中金」（TabGlassActive / SetTabSelected / StickyActive）不变；
    //   · 左栏类别筛选芯片 CatBtn（interactable=!selected 表达选中）保持旧「选中=不可点=金」惯例，不套新语义。
    //
    // 面板进不了测试进程 ⇒ 源码锁（剥注释后按原文断言，与既有 UiRefreshSkin*LockTests 同口径）。
    // ============================================================================================
    public class ForgeButtonActionLookTests
    {
        // ---------------- 一、DdUiKit：开关 / 工具 / 顶部高光引用 ----------------

        [Fact]
        public void DdUiKit_ActionLook_SwitchAndPublicTool_Exist()
        {
            string kit = SourceLockKit.StripComments(Src("src/DdUiKit.cs"));
            Assert.Contains("public bool ActionLook;", kit);
            Assert.Contains("public static void SetActionButtonLook(Button button)", kit);
            // 工具本体：只认 DdTabButton、只开开关并立刻按当前态刷一次（不碰 interactable / onClick / 导航）
            string tool = SourceLockKit.ExtractMethodBody(kit, "public static void SetActionButtonLook(Button button)");
            Assert.Contains("if (button is DdTabButton tab)", tool);
            Assert.Contains("tab.ActionLook = true;", tool);
            Assert.Contains("tab.RefreshLookNow();", tool);
            Assert.DoesNotContain("interactable", tool);
            Assert.DoesNotContain("onClick", tool);
            // 顶部 1px 高光（FrameInner）的引用：NativeTab 创建时存入 DdTabButton
            Assert.Contains("public Image FrameInnerImage;", kit);
            Assert.Contains("btn.FrameInnerImage = inner;", kit);
        }

        // ---------------- 二、DdUiKit：两态取值对照 + 旧默认路径未被改 ----------------

        [Fact]
        public void DdUiKit_ActionLook_TwoStates_UseAgreedColors()
        {
            string cls = TabButtonClass();
            string branch = ActionLookBranch(cls);

            // 分支入口：ActionLook 且未被 StickyActive 钉住选中
            Assert.StartsWith("if (ActionLook && !StickyActive)", branch);
            // 可点（非 Disabled）：深炭底 DisabledBg + idle 金框 + 顶部高光 FrameHi
            Assert.Contains("if (BgImage != null) BgImage.color = K(actionDisabled ? p.TabGlassIdle : p.DisabledBg);", branch);
            Assert.Contains("if (FrameImage != null) FrameImage.color = K(actionDisabled ? p.TabGlassIdle : IdleFrameColor);", branch);
            Assert.Contains("FrameInnerImage.color = actionDisabled ? K(p.EdgeClear) : K(p.FrameHi);", branch);
            // 字：可点 = 暖白 TabGlassIdleText，不可点 = 淡灰 DisabledText；删红行等 PinTabLabelColor 钉色优先
            Assert.Contains("LabelText.color = K(PinLabelColor ? PinnedLabelColor", branch);
            Assert.Contains(": (actionDisabled ? p.DisabledText : p.TabGlassIdleText));", branch);
            // 反向锁：动作按钮外观里不得出现「选中金」两常量（选中语义只归 StickyActive / SetTabSelected 那条路）
            Assert.DoesNotContain("TabGlassActive", branch);
            Assert.DoesNotContain("TabActiveFrame", branch);
            Assert.DoesNotContain("ActiveBgColor", branch);
        }

        [Fact]
        public void DdUiKit_LegacyDefaultPath_And_DimWhenDisabled_AreUntouched()
        {
            // 旧路径是其它面板（页签 / 模式行 / 芯片 / 旧 SetDisabledLookDim 站点）在用的，行为一字不许变。
            string cls = TabButtonClass();
            // DimWhenDisabled 分支（批 C P4）仍在、原样：底 = DisabledBg、字 = DisabledText
            Assert.Contains("if (DimWhenDisabled && state == SelectionState.Disabled)", cls);
            Assert.Contains("if (FrameImage != null) FrameImage.color = K(p.DisabledBg);", cls);
            Assert.Contains("if (LabelText != null) LabelText.color = K(p.DisabledText);", cls);
            // 默认分支仍在、原样：Disabled 仍按「当前页签激活档」（选中金）处理
            Assert.Contains("bool active = StickyActive || state == SelectionState.Selected || state == SelectionState.Disabled;", cls);
            Assert.Contains("if (FrameImage != null) FrameImage.color = K(active ? ActiveFrameColor : IdleFrameColor);", cls);
            Assert.Contains("if (BgImage != null) BgImage.color = K(active ? ActiveBgColor : IdleBgColor);", cls);
            Assert.Contains(": (active ? p.TabGlassActiveText : p.TabGlassIdleText));", cls);
            // 旧工具仍在且语义未动（只开 DimWhenDisabled）
            string kit = SourceLockKit.StripComments(Src("src/DdUiKit.cs"));
            string dim = SourceLockKit.ExtractMethodBody(kit, "public static void SetDisabledLookDim(Button button)");
            Assert.Contains("if (button is DdTabButton tab) tab.DimWhenDisabled = true;", dim);
            Assert.DoesNotContain("ActionLook", dim);
        }

        // ---------------- 三、调色板常量零改动（方案 A：不改色，只换「哪一对色」） ----------------

        [Fact]
        public void Palette_Constants_Unchanged_ByColorSwapPlan()
        {
            string kit = SourceLockKit.StripComments(Src("src/DdUiKit.cs"));
            Assert.Contains("DisabledBg = new Color(0.11f, 0.12f, 0.14f, GlassAlpha);", kit);
            Assert.Contains("TabGlassIdle = new Color(0.16f, 0.16f, 0.17f, GlassAlpha);", kit);
            Assert.Contains("DisabledText = new Color(0.56f, 0.55f, 0.50f, 0.85f);", kit);
            Assert.Contains("TabGlassIdleText = new Color(0.91f, 0.87f, 0.78f, 1f);", kit);
            Assert.Contains("TabGlassActive = new Color(0.55f, 0.35f, 0.06f, 0.92f);", kit);
            Assert.Contains("TabGlassActiveText = new Color(1f, 0.96f, 0.85f, 1f);", kit);
            Assert.Contains("TabIdleFrame = DisplayHex(\"#AD841E\", GlassEdgeAlpha);", kit);
            Assert.Contains("TabActiveFrame = DisplayHex(\"#AD6707\", GlassEdgeAlpha);", kit);
            Assert.Contains("FrameHi = Hex(\"#E39E53\");", kit);
        }

        // ---------------- 四、工坊面板：全部动作按钮走 ForgeTab，唯一例外 CatBtn ----------------

        [Fact]
        public void ForgePanel_AllActionButtons_GoThroughForgeTab_ExceptCategoryChips()
        {
            string panel = SourceLockKit.StripComments(Src("src/SkillForgePanel.cs"));
            // 包装器本体：NativeTab + SetActionButtonLook（一处单点）
            string helper = SourceLockKit.ExtractMethodBody(panel,
                "private static Button ForgeTab(\n            Transform parent,\n            string name,\n            string label,\n            Vector2 pos,\n            Vector2 size,\n            int fontSize,\n            out TMP_Text tmpLabel)");
            // B35：入口钮（name == "SkillForgeEntry"）走 Legacy 皮肤且不套动作按钮外观；工坊面板内 57 处仍原样。
            Assert.Contains("Button btn = DdUiKit.NativeTab(parent, name, label, pos, size, fontSize, out tmpLabel, skin);", helper);
            Assert.Contains("if (skin == null) DdUiKit.SetActionButtonLook(btn);", helper);
            Assert.Contains("string.Equals(name, \"SkillForgeEntry\", StringComparison.Ordinal)", helper);
            // 直接调 NativeTab 的只剩两处 = 包装器本体自己 + 类别筛选芯片 CatBtn
            // （CatBtn 保持旧「选中=不可点=金」惯例，不套新语义）。新增按钮绕过包装器 ⇒ 本数变 3 即红。
            Assert.Equal(2, CountOf(panel, "DdUiKit.NativeTab("));
            int catAt = panel.IndexOf("DdUiKit.NativeTab(s_panelRoot, \"CatBtn\" + i, \"\",", StringComparison.Ordinal);
            Assert.True(catAt >= 0, "两处直调 DdUiKit.NativeTab 之一必须是类别芯片 CatBtn");
            Assert.Equal(1, CountOf(panel, "SetActionButtonLook("));
            // 旧 SetDisabledLookDim（5 处：保存 / 删除模板 / 被动模式行 / 加段 / 删段）已全部由动作按钮外观接管
            Assert.DoesNotContain("SetDisabledLookDim", panel);
            // 覆盖面：工坊面板动作按钮 57 处全部经 ForgeTab（直接数 `= ForgeTab(` 赋值点）
            int calls = CountOf(panel, "= ForgeTab(");
            Assert.True(calls >= 50, "ForgeTab( 调用点过少，疑似有按钮绕过包装器：" + calls);
            // 既有可点性判据不动（只换外观，不碰 interactable）
            Assert.Contains("s_saveBtn.interactable = report.CanSave;", panel);
            Assert.Contains("deleteBtn.interactable = canDelete;", panel);
            Assert.Contains("addSegBtn.interactable = false;", panel);
            Assert.Contains("removeSegBtn.interactable = false;", panel);
        }

        [Fact]
        public void ForgePanel_CategoryChips_KeepLegacySelectedSemantics()
        {
            string panel = SourceLockKit.StripComments(Src("src/SkillForgePanel.cs"));
            // 类别芯片「选中」仍靠 interactable = !selected 表达（⇒ 走 DdTabButton 默认 Disabled = 当前页签激活档金底）
            string refresh = SourceLockKit.ExtractMethodBody(panel, "private static void RefreshCategoryButtons()");
            Assert.Contains("btn.interactable = !selected;", refresh);
            Assert.DoesNotContain("SetActionButtonLook", refresh);
            Assert.DoesNotContain("SetTabSelected", refresh);
            // 芯片创建不套动作按钮外观
            Assert.DoesNotContain("ForgeTab(s_panelRoot, \"CatBtn\"", panel);
            // 画红行等钉色入口仍在（动作按钮外观下 PinTabLabelColor 优先，不被态色覆盖）
            Assert.Contains("DdUiKit.PinTabLabelColor(s_libraryRejectBtn, DdUiKit.NativePalette.WarnRed);", panel);
        }

        // ---------------- helpers ----------------

        private static string TabButtonClass()
        {
            string raw = Src("src/DdUiKit.cs");
            int i = raw.IndexOf("private sealed class DdTabButton : Button", StringComparison.Ordinal);
            Assert.True(i >= 0, "找不到 DdTabButton");
            return SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(raw, "private sealed class DdTabButton : Button", i));
        }

        /// <summary>切出 DoStateTransition 里 ActionLook 分支本体（自 if 起到紧随其后的 DimWhenDisabled 分支前）。</summary>
        private static string ActionLookBranch(string cls)
        {
            int at = cls.IndexOf("if (ActionLook && !StickyActive)", StringComparison.Ordinal);
            Assert.True(at >= 0, "找不到 ActionLook 分支");
            int end = cls.IndexOf("if (DimWhenDisabled && state == SelectionState.Disabled)", at, StringComparison.Ordinal);
            Assert.True(end > at, "ActionLook 分支后找不到 DimWhenDisabled 分支（旧路径须保留）");
            return cls.Substring(at, end - at).TrimEnd();
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int n = 0, idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        private static string Src(string rel, [CallerFilePath] string thisFile = null)
        {
            DirectoryInfo dir = new FileInfo(thisFile).Directory;
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "DouluoDalu.csproj")))
                dir = dir.Parent;
            Assert.True(dir != null, "找不到仓库根（DouluoDalu.csproj）");
            return File.ReadAllText(Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
        }
    }
}
