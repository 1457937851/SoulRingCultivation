using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// fix 批 1b · D-17 锁（甲案：lint 框内滚动 + 全量显示）。
    /// <para>四条钉死：① 折叠机制（FitLintIssueLines / LintOverflowNote / maxVisibleLines / 「另有 N 条未显示」）全绝迹；
    /// ② lint 区是滚动容器且**位置/高度契约不变**（506 / 48）；③ 内容高随文本增长 —— 唯一写入点 SetLintText 用
    /// **显式宽重载**测高写 LayoutElement（禁无宽重载）；④ 渲染源是**全量** issue 行（无人为截断），
    /// 且自检 utility（CountWrappedLines / LintCharsPerLine）保留、退役符号真删。</para>
    /// </summary>
    public sealed class FixBatch1bLintScrollLockTests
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

        private static int CountOf(string text, string needle)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        [Fact]
        public void D17_FoldMechanism_IsGone()
        {
            string panel = Panel();
            Assert.DoesNotContain("FitLintIssueLines", panel);
            Assert.DoesNotContain("LintOverflowNote", panel);
            Assert.DoesNotContain("maxVisibleLines", panel);
            Assert.DoesNotContain("另有", panel);          // 「…另有 N 条未显示」计数行文案绝迹

            // 退役符号真删（不是留着不用）：常量与方法都应从类型上消失。
            Type editing = typeof(SkillForgeEditing);
            Assert.Null(editing.GetField("LintVisibleLines", BindingFlags.Public | BindingFlags.Static));
            Assert.Null(editing.GetMethod("LintOverflowNote", BindingFlags.Public | BindingFlags.Static));
            // 自检 utility 保留（测量口径仍被测试消费，禁孤儿）。
            Assert.NotNull(editing.GetField("LintCharsPerLine", BindingFlags.Public | BindingFlags.Static));
            Assert.NotNull(editing.GetMethod("CountWrappedLines", BindingFlags.Public | BindingFlags.Static));
        }

        [Fact]
        public void D17_LintArea_IsScrollContainer_WithLayoutContractKept()
        {
            string panel = Panel();
            // 滚动容器 + 位置/高度契约（506 / 48f）不变；TMP 进 content。
            Assert.Contains("DdUiKit.NativeScrollBox(s_panelRoot, \"LintScroll\", new Vector2(RightX, 506f), new Vector2(RightW, 72f)", panel);
            Assert.Contains("DdUiKit.NativeText(lintContent, \"LintText\"", panel);
            Assert.DoesNotContain("\"LintText\", new Vector2(RightX,", panel);
            Assert.DoesNotContain("new Vector2(RightW, 36f)", panel);
            // 全量铺开：不再用 Ellipsis 截断。
            Assert.Contains("s_lintText.overflowMode = TextOverflowModes.Overflow;", panel);
            // 只锁 lint 控件本身不回 Ellipsis（其它文本控件的 Ellipsis 与本项无关）。
            Assert.DoesNotContain("s_lintText.overflowMode = TextOverflowModes.Ellipsis;", panel);
        }

        [Fact]
        public void D17_ContentHeight_GrowsWithText_ViaExplicitWidthMeasure()
        {
            string panel = Panel();
            string setter = SourceLockKit.ExtractMethodBody(panel, "private static void SetLintText(string text)");
            // 显式宽测高（禁无宽重载），宽度走派生链（ContentWidthFor(RightW)=567，无字面量）。
            Assert.Contains("SkillForgeHintRowLayout.ContentWidthFor(RightW)", setter);
            Assert.Contains("GetPreferredValues(s_lintText.text, width, 0f)", setter);
            Assert.DoesNotContain("GetPreferredValues(s_lintText.text)", setter);
            // 写 LayoutElement（min + preferred）⇒ ContentSizeFitter 才能把内容撑高、滚动条才出现。
            Assert.Contains("le.minHeight = h;", setter);
            Assert.Contains("le.preferredHeight = h;", setter);
            // 唯一写入点（审察 B-1b-2 口径纠）：**setter 体内恰 1 处**真赋值，setter 之外零裸赋值。
            // 原口径「整面板 DoesNotContain」会把 setter 自己那处合法赋值也禁掉 ⇒ 逼出「自递归规避」的灾难写法
            // （SetLintText 内调 SetLintText ⇒ 无限递归 StackOverflow），故改为「恰 1 处 + 必须落在 setter 内 + 自调用绝迹」。
            Assert.Contains("s_lintText.text = text ?? \"\";", setter);
            Assert.DoesNotContain("SetLintText(text", setter);   // 自调用回归锁（防再次写成递归）
            Assert.Equal(1, CountOf(panel, "s_lintText.text = "));
            string panelMinusSetter = panel.Replace(setter, string.Empty);
            Assert.DoesNotContain("s_lintText.text = ", panelMinusSetter);   // setter 外零裸赋值
        }

        [Fact]
        public void D17_RenderSource_IsAllIssues_WithoutBudgetBreak()
        {
            string panel = Panel();
            string rebuild = SourceLockKit.ExtractMethodBody(panel, "private static void RebuildLint()");
            // 全量循环（无 usedLines/max/break 预算），incomplete 仍排在 issue 行之后。
            Assert.Contains("for (int i = 0; i < ordered.Count; i++)", rebuild);
            Assert.DoesNotContain("usedLines", rebuild);
            Assert.DoesNotContain("int max =", rebuild);
            int loop = rebuild.IndexOf("for (int i = 0; i < ordered.Count; i++)", StringComparison.Ordinal);
            int incomplete = rebuild.IndexOf("lines.Add(incomplete);", StringComparison.Ordinal);
            Assert.True(loop >= 0 && incomplete > loop, "incomplete 必须在全量 issue 行之后追加");
            // 红优先顺序仍在（红→黄→绿三段收集）。
            Assert.Contains("CollectSeverity(ordered, report.Issues, SkillDefLintSeverity.Red);", rebuild);
            Assert.Contains("CollectSeverity(ordered, report.Issues, SkillDefLintSeverity.Yellow);", rebuild);
            Assert.Contains("CollectSeverity(ordered, report.Issues, SkillDefLintSeverity.Green);", rebuild);
        }

        [Fact]
        public void D17_MeasureWidth_DerivationIs567()
        {
            // ContentWidthFor(588) = 588 − 17 − 4 = 567（lint 内容无 label 内缩那一档）。
            Assert.Equal(567f, SkillForgeHintRowLayout.ContentWidthFor(588f), 3);
            Assert.Equal(0f, SkillForgeHintRowLayout.ContentWidthFor(8f), 3);
        }
    }
}
