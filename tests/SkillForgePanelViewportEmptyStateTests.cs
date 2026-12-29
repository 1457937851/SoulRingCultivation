using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-R1d C01/C02 xUnit 契约（参数面板视口 150→≥200 全可见 + 空态引导脱离试放结果区）。
    ///
    /// **可测边界（如实声明）**：`tests/DouluoDalu.Tests.csproj` 只引用 `src/Core/DouluoDalu.Core.csproj`，
    /// 不引用插件程序集（插件侧依赖 UnityEngine/BepInEx，测试进程内无法加载）。所以：
    ///   · **纯核心规则（R1d-r3 起 SkillForgeEmptyStateRules 已迁到 src/Core）→ 直接调用真类做行为断言**；
    ///   · `SkillForgePanel` 里的 `public const` 与私有方法 → 仍走仓库既有「源码锁」范式
    /// （同 SkillCompositionScope06Tests.ReadSource）：读 `src/SkillForgePanel.cs` 原文，
    ///   · 常量值 → 解析后做算术断言（视口 ≥ 200 且 ≥ 7 行实际所需）；
    ///   · 调用点 → 锁「视口/行高/文案/隐藏闸」四处接线无字面量回退。
    /// **纯渲染不可测部分（明说未覆盖）**：TMP 实际像素排布、滚动条是否出现、文字是否被裁、卡片流遮挡关系，
    /// 这些只能在端内看（显卡驱动 + Canvas 布局），xUnit 无 Unity 运行时，本文件不假装覆盖。
    /// </summary>
    public sealed class SkillForgePanelViewportEmptyStateTests
    {
        // ---------------- ① C01 视口常量与算术 ----------------

        [Fact]
        public void ParamPanelViewportHeight_IsAtLeast200()
        {
            // 19#1 要求 ≥180、20#7 要求 200；本单单点下限 = 200（不达 200 直接红）。
            float h = ConstFloat("ParamPanelViewportHeight");
            Assert.True(h >= 200f, "参数面板视口高度 " + h + " < 200，未达 20#7 签字承诺");
        }

        [Fact]
        public void ParamPanelViewportHeight_FitsWuhunRowPlusSixRows_AfterSingleTier()
        {
            // 批 C P3a（2026-12-11 单档化）：原行数真源 SkillForgeFieldControls.BasicKnobs（基础档 6 旋钮）已整表退役，
            // 参数面板行数改由「当前选中的卡」决定（基础卡 12+ 行、各层卡若干行），面板是原生 ScrollRect ⇒ **不再承诺
            // 「首屏全可见」**，只承诺「首屏至少容下武魂常驻行 + 6 行」这个封板下限（222 常量与行高/间距一字未改）。
            int rows = 1 + 6;
            Assert.Equal(7, rows);

            float rowH = ConstFloat("ParamPanelRowHeight");
            float spacing = ConstFloat("ParamPanelRowSpacing");
            float inset = ConstFloat("ParamPanelVerticalInset");

            // 与 DdUiKit.NativeScrollBox 同口径：内容 = 上下 padding(inset*2) + n*rowH + (n-1)*spacing；
            // 视口相对滚动框上下各内缩 inset → 框高需 ≥ 内容 + inset*2。
            float content = inset * 2f + rows * rowH + (rows - 1) * spacing;
            float needed = content + inset * 2f;

            Assert.Equal(214f, content, 3);   // 4+4+7*26+6*4
            Assert.Equal(222f, needed, 3);    // 214+8
            Assert.True(needed > 200f, "核算前提已变：222 应大于 200，否则本单「200 不够」结论需重写");
            Assert.True(ConstFloat("ParamPanelViewportHeight") >= needed,
                "视口 " + ConstFloat("ParamPanelViewportHeight") + " 容不下武魂行+6 行（需 " + needed
                + "）→ 封板下限承诺不成立");
        }

        [Fact]
        public void ParamPanelHeightFor200_WouldOnlyFitSixRows_DocumentsWhyNot200()
        {
            // 反向锁：200 的视口只有 192，按 30 行距只容 6 行（30*6+4=184 ≤ 192 < 214）。
            // 若有人把常量改回 200，本断言不拦（那是 ≥200 的下限），但这条算术证明「200 不够」的结论不会漂。
            float rowH = ConstFloat("ParamPanelRowHeight");
            float spacing = ConstFloat("ParamPanelRowSpacing");
            float inset = ConstFloat("ParamPanelVerticalInset");
            float viewport200 = 200f - inset * 2f;               // 192
            int sixRows = (int)Math.Floor((viewport200 - inset * 2f + spacing) / (rowH + spacing));
            Assert.Equal(6, sixRows);
            Assert.True(sixRows < 7, "200 的视口只能容 6 行 < 武魂行+6 行下限");
        }

        // ---------------- ② C01 调用点接线（无字面量回退） ----------------

        [Fact]
        public void ParamScroll_UsesViewportConstants_NoHardcoded150()
        {
            string call = ExtractCall("DdUiKit.NativeScrollBox(s_panelRoot, \"ParamScroll\"");
            Assert.Contains("ParamPanelViewportHeight", call, StringComparison.Ordinal);
            Assert.DoesNotContain("150f", call, StringComparison.Ordinal);
            Assert.Contains("ParamPanelRowSpacing", call, StringComparison.Ordinal);
            Assert.Contains("ParamPanelVerticalInset", call, StringComparison.Ordinal);
        }

        [Fact]
        public void BuildControlRow_RowHeight_IsSingleSourced()
        {
            // 只锁 BuildControlRow（参数面板行工厂）；其它编辑器（payload/segment 等）各有自己的局部行高，不在本单范围。
            string body = ExtractMethodBody("private static void BuildControlRow(RectTransform content, string name, SkillForgeControl control)");
            Assert.Contains("const float rowH = ParamPanelRowHeight;", body, StringComparison.Ordinal);
            Assert.DoesNotContain("const float rowH = 26f;", body, StringComparison.Ordinal);
        }

        [Fact]
        public void RightColumnStack_FitsInsidePanelHeight_WithFourPxBottomMargin()
        {
            float panelH = ConstFloat("PanelH");
            float paramY = VectorArg("DdUiKit.NativeScrollBox(s_panelRoot, \"ParamScroll\"", 0, 1);
            // fix 批 1b · D-17：lint 区由裸 TMP 改**滚动容器**（TMP 进 content）⇒ 位置解析口改 LintScroll；
            // 布局算术（506 / 高 48 / 与试放结果区相邻 / 底部 4px）逐项保持不变。
            float lintY = VectorArg("DdUiKit.NativeScrollBox(s_panelRoot, \"LintScroll\"", 0, 1);
            float trialY = VectorArg("DdUiKit.NativeText(s_panelRoot, \"TrialResult\"", 0, 1);
            float budgetY = VectorArg("DdUiKit.NativeText(s_panelRoot, \"BudgetText\"", 0, 1);
            float descY = VectorArg("DdUiKit.NativeText(s_panelRoot, \"DescPreview\"", 0, 1);
            float descH = VectorArg("DdUiKit.NativeText(s_panelRoot, \"DescPreview\"", 1, 1);

            // 自上而下的顺序单调（无重叠、无倒插）
            Assert.True(paramY < lintY, "参数面板必须在 lint 之上");
            Assert.True(lintY < trialY, "lint 必须在试放结果区之上");
            Assert.True(trialY < budgetY, "试放结果区必须在预算行之上");
            Assert.True(budgetY < descY, "预算行必须在描述预览之上");

            // 参数面板底部让出 4px 给 lint；lint 底(UX 批 D-24：外框 48→72) 与试放结果区相邻（refine#10 口径）
            Assert.Equal(4f, lintY - (paramY + ConstFloat("ParamPanelViewportHeight")), 3);
            Assert.Equal(72f + 0f, trialY - lintY, 3);

            // UX 批 D-32（P5=A）：预算行改换行并预留最坏 3 行高度 54f（非 2 行 36f）；
            // 下栈：预算底 → +4 gap → 20 按钮行 → +2 gap → DescPreview（故 descY − 预算底 = 26）。
            float budgetH = VectorArg("DdUiKit.NativeText(s_panelRoot, \"BudgetText\"", 1, 1);
            Assert.Equal(54f, budgetH, 3);
            Assert.Equal(26f, descY - (budgetY + budgetH), 3);

            // 最低元素不出面板（封板版就是 4px 底边距 → 抬视口后必须同步抬面板，否则被裁）
            float bottom = descY + descH;
            Assert.Equal(4f, panelH - bottom, 3);
        }

        // ---------------- ③ C02 空态引导（脱离试放隐藏闸） ----------------

        [Fact]
        public void EmptyHint_TextLiteral_IsSingleSource()
        {
            // 铁约束③：引导文案字面量只允许在 Core 规则类里出现 1 次；插件层 0 次（R1d-r3 迁层后）。
            string core = CoreRuleSource();
            Assert.Equal(1, CountOccurrences(core, "请从左侧选择模板开始"));
            Assert.Contains("public const string HintText = \"请从左侧选择模板开始\";", core, StringComparison.Ordinal);
            Assert.Equal(0, CountOccurrences(Source(), "请从左侧选择模板开始"));
        }

        [Fact]
        public void EmptyHint_Creation_IsNotGatedByTrialCastVisible()
        {
            // 铁约束：默认 cfg（TrialCastVisible=false）下引导也必须可见 → 创建块不得被试放闸包住。
            string block = ExtractBlockFrom("s_emptyHint = DdUiKit.NativeText");
            Assert.DoesNotContain("TrialCastVisible", block, StringComparison.Ordinal);
            Assert.Contains("SkillForgeEmptyStateRules.HintText", block, StringComparison.Ordinal);
            Assert.Contains("SetActive(false)", block, StringComparison.Ordinal); // 建好先藏，选中即藏、未选即显
        }

        [Fact]
        public void RefreshEditor_HintActivation_UsesRuleFunction()
        {
            string body = ExtractMethodBody("private static void RefreshEditor()");
            Assert.Contains("SkillForgeEmptyStateRules.IsHintVisible(hasSelection)", body, StringComparison.Ordinal);
            Assert.Contains("s_emptyHint.gameObject.SetActive(", body, StringComparison.Ordinal);
            // R1d-r3 双显修：试放结果区只清空，不得再回显同一句引导（引导唯一落点 = 卡片流区 s_emptyHint）
            Assert.Contains("s_trialResult.text = \"\";", body, StringComparison.Ordinal);
            Assert.DoesNotContain("SkillForgeEmptyStateRules.HintText", body, StringComparison.Ordinal);
        }

        // ---------------- ④ C02 规则语义（R1d-r3 迁 Core 后直接调真类） ----------------

        [Fact]
        public void HintText_IsNonEmptyUiCopy()
        {
            // 不在这里再写一份字面量（那会变成第二个真源），只锁“能上屏且无脏空白”。
            Assert.False(string.IsNullOrWhiteSpace(SkillForgeEmptyStateRules.HintText));
            Assert.Equal(SkillForgeEmptyStateRules.HintText, SkillForgeEmptyStateRules.HintText.Trim());
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void ShouldShow_TrueExactlyWhenNoSelection(bool hasSelection, bool expected)
        {
            Assert.Equal(expected, SkillForgeEmptyStateRules.ShouldShow(hasSelection));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void IsHintVisible_TracksSelectionOnly(bool hasSelection, bool expected)
        {
            Assert.Equal(expected, SkillForgeEmptyStateRules.IsHintVisible(hasSelection));
            // 与 ShouldShow 同义：两个入口不得漂移
            Assert.Equal(SkillForgeEmptyStateRules.ShouldShow(hasSelection), SkillForgeEmptyStateRules.IsHintVisible(hasSelection));
        }

        [Fact]
        public void RulesClass_LivesInCore_NoTrialOrUnityDependency()
        {
            // J1 分层锁：规则类必须在 src/Core（纯核心层）；J2 死参：首参 trialEntryVisible 已删，
            // “试放隐藏 ≠ 引导隐藏”改由结构兜住——Core 文件里连试放旗标标识符都不许出现。
            string core = CoreRuleSource();
            Assert.Contains("public static class SkillForgeEmptyStateRules", core, StringComparison.Ordinal);
            Assert.Contains("public static bool IsHintVisible(bool hasSelection)", core, StringComparison.Ordinal);
            Assert.DoesNotContain("Trial", core, StringComparison.Ordinal);
            Assert.DoesNotContain("UnityEngine", core, StringComparison.Ordinal);
            // 面板层不得再自带一份规则类（否则 xUnit 走不到、分层违例复发）
            Assert.DoesNotContain("class SkillForgeEmptyStateRules", Source(), StringComparison.Ordinal);
        }

        [Fact]
        public void TrialResult_StillHiddenByTrialGate_ZeroRegression()
        {
            // 铁约束①：试放按钮 + 试放结果区保持隐藏（尘 2026-11-29 拍板），本单不得顺手复活。
            string src = Source();
            Assert.Contains("if (!TrialCastVisible) s_trialResult.gameObject.SetActive(false);", src, StringComparison.Ordinal);
            Assert.Contains("if (!TrialCastVisible) s_trialBtn.gameObject.SetActive(false);", src, StringComparison.Ordinal);
        }

        // ---------------- 源码锁辅助（照 SkillCompositionScope06Tests 范式） ----------------

        private static string Source()
        {
            string path = Path.Combine(RepoRoot(), "src", "SkillForgePanel.cs");
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>读纯核心规则类 src/Core/SkillForgeEmptyStateRules.cs（该类已在本测试进程内可直接调用）。</summary>
        private static string CoreRuleSource()
        {
            string path = Path.Combine(RepoRoot(), "src", "Core", "SkillForgeEmptyStateRules.cs");
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>解析 `public const float NAME = 123f;` / `int` 的数值。</summary>
        private static float ConstFloat(string name)
        {
            var m = Regex.Match(Source(), @"const\s+(?:float|int)\s+" + Regex.Escape(name) + @"\s*=\s*(-?[0-9.]+)f?\s*;");
            Assert.True(m.Success, "源码里找不到常量：" + name);
            return float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        /// <summary>从某调用点开始取到该语句结束（'(' ')' 配平），供「调用参数里没有旧字面量」类断言用。</summary>
        private static string ExtractCall(string anchor)
        {
            string src = Source();
            int start = src.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(start >= 0, "源码里找不到调用：" + anchor);
            int open = src.IndexOf('(', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '(') depth++;
                else if (src[i] == ')')
                {
                    depth--;
                    if (depth == 0) return src.Substring(start, i - start + 1);
                }
            }
            Assert.Fail("调用未闭合：" + anchor);
            return "";
        }

        /// <summary>取调用里第 vectorIndex 个 Vector2 实参的第 axis 个分量（0=x，1=y）；标识符分量返回 NaN。</summary>
        private static float VectorArg(string anchor, int vectorIndex, int axis)
        {
            string call = ExtractCall(anchor);
            var matches = Regex.Matches(call, @"new Vector2\(([^()]*)\)");
            Assert.True(matches.Count > vectorIndex, "调用里找不到第 " + vectorIndex + " 个 Vector2 实参：" + anchor);
            string[] parts = matches[vectorIndex].Groups[1].Value.Split(',');
            Assert.True(parts.Length > axis, "Vector2 实参不是两个分量：" + matches[vectorIndex].Value);
            string raw = parts[axis].Trim().TrimEnd('f', 'F');
            float parsed;
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : float.NaN;
        }

        /// <summary>从锚点行起的整段语句块（到行尾 ';' 且括号配平为止），用于「块内不得出现某闸」断言。</summary>
        private static string ExtractBlockFrom(string anchor)
        {
            string src = Source();
            int start = src.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(start >= 0, "源码里找不到锚点：" + anchor);
            int end = src.IndexOf("SetActive(false);", start, StringComparison.Ordinal);
            Assert.True(end > start, "锚点块缺少收尾标记：" + anchor);
            return src.Substring(start, end + "SetActive(false);".Length - start);
        }

        private static string ExtractMethodBody(string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(Source(), signature);
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            int count = 0;
            int from = 0;
            while (true)
            {
                int at = haystack.IndexOf(needle, from, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                from = at + needle.Length;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
