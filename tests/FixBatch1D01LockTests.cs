using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 1 · D-01 锁：说明行自适应高（几何分支）+ 下拉列表不透明背衬（透字分支）。
    /// <para>几何分支的判据核心只有一条：**测宽 = 显示宽 = 派生链值**（D-13 的病根就是测宽≠显示宽）。
    /// 透字分支的判据：Dropdown 的 List 下必须先有一层不透明 Backing（CardFill），且它排在 Bg 之前。</para>
    /// </summary>
    public sealed class FixBatch1D01LockTests
    {
        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string Src(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(parts))).Replace("\r\n", "\n");
        }

        private static string Panel()
        {
            return SourceLockKit.StripComments(Src("src", "SkillForgePanel.cs"));
        }

        // ---------------- 纯函数（派生链 / 高度数学） ----------------

        [Fact]
        public void D01_TextWidth_Derivation_Is559_FromRightColumnWidth()
        {
            // 588 − 17(viewport) − 4(layout padding) − 8(label 内缩) = 559（审察 B-4 钉死值）。
            Assert.Equal(559f, SkillForgeHintRowLayout.TextWidthFor(588f), 3);
            // 负值收敛到 0（极端窄栏不产负宽）。
            Assert.Equal(0f, SkillForgeHintRowLayout.TextWidthFor(4f), 3);
            // 分量常数即派生链本体（改任一项都必须走这里，禁面板另写）。
            Assert.Equal(17f, SkillForgeHintRowLayout.ViewportInsetH, 3);
            Assert.Equal(4f, SkillForgeHintRowLayout.LayoutPadH, 3);
            Assert.Equal(8f, SkillForgeHintRowLayout.LabelInsetH, 3);
        }

        [Fact]
        public void D01_Height_AddsPadding_AndClampsToRowHeight()
        {
            Assert.Equal(26f, SkillForgeHintRowLayout.Height(0f), 3);      // 夹最小高
            Assert.Equal(26f, SkillForgeHintRowLayout.Height(10f), 3);     // 10+8=18 < 26 ⇒ 26
            Assert.Equal(56f, SkillForgeHintRowLayout.Height(48f), 3);     // 3~4 行文本不再被压成 26
            Assert.Equal(22f, SkillForgeHintRowLayout.LabelHeight(30f), 3);
            Assert.Equal(0f, SkillForgeHintRowLayout.LabelHeight(4f), 3);  // 负值收敛
        }

        // ---------------- 面板消费（显式宽测高 / 单源 / 背衬顺序） ----------------

        [Fact]
        public void D01_HintRows_MeasureWithExplicitWidth_AndShareOneWidthSource()
        {
            string panel = Panel();

            // 单源：HintTextWidth 由 Core 派生链给出（禁 559 字面量）。
            Assert.Contains("private static float HintTextWidth { get { return SkillForgeHintRowLayout.TextWidthFor(RightW); } }", panel);
            Assert.DoesNotContain("559f", panel);

            // 测高助手：显式宽度重载 + 同时改 LayoutElement 与行根/label（否则垂直布局仍按旧高分配）。
            string apply = SourceLockKit.ExtractMethodBody(panel, "private static void ApplyHintRowHeight(ControlRow row, string text)");
            Assert.Contains("GetPreferredValues(text, width, 0f)", apply);
            Assert.DoesNotContain("GetPreferredValues(text)", apply);
            Assert.Contains("SkillForgeHintRowLayout.Height(pref)", apply);
            Assert.Contains("le.minHeight = h;", apply);
            Assert.Contains("le.preferredHeight = h;", apply);

            // 两个说明行工厂都必须走助手，且 label 宽 = HintTextWidth（显示宽与测宽同源）。
            string hint = SourceLockKit.ExtractMethodBody(panel, "private static void BuildHintRow(RectTransform content, string rowName, string text)");
            Assert.Contains("ApplyHintRowHeight(row, text);", hint);
            Assert.Contains("new Vector2(HintTextWidth, 18f)", hint);
            Assert.DoesNotContain("new Vector2(400f, 18f)", hint);

            string warn = SourceLockKit.ExtractMethodBody(panel, "private static void BuildWarnHintRow(RectTransform content, string rowName, string text)");
            Assert.Contains("ApplyHintRowHeight(row, text);", warn);
            Assert.Contains("new Vector2(HintTextWidth, 18f)", warn);
            Assert.DoesNotContain("new Vector2(400f, 18f)", warn);
        }

        [Fact]
        public void D01_DropdownList_HasOpaqueBacking_BeforeBg()
        {
            string panel = Panel();
            string overlay = SourceLockKit.ExtractMethodBody(panel, "private static void EnsureDropdownOverlay()");
            Assert.Contains("\"Backing\"", overlay);
            Assert.Contains("DdUiKit.NativePalette.CardFill", overlay);
            // 背衬必须排在 Bg 之前（同级更早 ⇒ 渲染在更底层，否则不透明面会盖住列表本身）。
            int backing = overlay.IndexOf("\"Backing\"", StringComparison.Ordinal);
            int bg = overlay.IndexOf("\"Bg\"", StringComparison.Ordinal);
            Assert.True(backing >= 0 && bg >= 0 && backing < bg, "Backing 必须先于 Bg 创建");
            // 列表底/滚动框的既有配色不动（半透木纹是设计，不靠它解决可读性）。
            Assert.Contains("DdUiKit.NativePalette.ScrollWoodFill", overlay);
        }
    }
}
