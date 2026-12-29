using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 批 C · P0：魂技工坊输入框占位提示（placeholder）重叠修——机器锁。
    ///
    /// 缺陷：`BuildControlInput` / `BuildRawInput` 两处工厂里 `field.text` 先赋值、`field.placeholder`
    /// （以及占位 Text 本身）后建立 ⇒ 空值占位提示与真值同时可见（文字重叠）。
    /// 根因口径（审察 B5）：赋值顺序 + AddComponent/OnEnable 时序致 <c>ph.enabled</c> 未更新；
    /// **不断言 UnityEngine.UI 源码 setter 内部语义**（仓库内无证据可核），故修法 = 赋值顺序 +
    /// 显式 <c>ph.enabled = string.IsNullOrEmpty(值)</c> 兜底，本锁只锁这两条自洽事实。
    ///
    /// 覆盖面：面板内 uGUI <see cref="UnityEngine.UI.InputField"/> 工厂**只有**这两个方法（本锁断言恰好 2 处），
    /// 故 57 个调用点（BuildControlInput 外呼 5 + BuildRawInput 外呼 52）全部经修，无第三处漏网工厂。
    /// 插件侧渲染不可在本进程运行 ⇒ 如实走源码锁（同 SkillForgePanelViewportEmptyStateTests 范式）。
    /// </summary>
    public sealed class ForgePlaceholderOrderTests
    {
        private const string PanelPath = "src/SkillForgePanel.cs";

        // 方法体断言靶面：剔注释后仍保留字符串/char 字面量原文（SourceLockKit 单源截取，不本地计数花括号）。
        private static string PanelBody(string signature)
        {
            return SourceLockKit.ExtractMethodBody(SourceLockKit.StripComments(ReadSource(PanelPath)), signature);
        }

        // ============================================================================================
        // ① 赋值顺序：placeholder 绑定必须先于 text 回填（BuildControlInput）
        // ============================================================================================
        [Fact]
        public void ControlInput_PlaceholderBoundBeforeTextValue()
        {
            string body = PanelBody("private static InputField BuildControlInput(");

            int ph = body.IndexOf("field.placeholder = ph;", StringComparison.Ordinal);
            int text = body.IndexOf("field.text = control.CurrentValue", StringComparison.Ordinal);

            Assert.True(ph >= 0, "BuildControlInput 必须显式绑定 field.placeholder = ph（否则占位提示永不显示）");
            Assert.True(text >= 0, "BuildControlInput 必须回填 field.text = control.CurrentValue");
            Assert.True(ph < text,
                "BuildControlInput 赋值顺序错：field.placeholder 必须先于 field.text（旧序致占位提示与真值重叠）。ph="
                + ph + " text=" + text);
        }

        // ============================================================================================
        // ② 显式 enabled 兜底（BuildControlInput）：不依赖 InputField setter 内部是否更新 ph.enabled
        // ============================================================================================
        [Fact]
        public void ControlInput_ExplicitPlaceholderEnabledFollowsValue()
        {
            string body = PanelBody("private static InputField BuildControlInput(");

            Assert.Contains("if (ph != null) ph.enabled = string.IsNullOrEmpty(control.CurrentValue);",
                body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // ③ 占位 Text 建立 + 绑定都必须早于 text 回填（BuildRawInput：旧序占位块整段在 field.text 之后）
        // ============================================================================================
        [Fact]
        public void RawInput_PlaceholderCreatedAndBoundBeforeTextValue()
        {
            // 锚点取 6 参重载：5 参重载只是转发行（无占位块），锁错方法会静默假绿/假红。
            string body = PanelBody("private static InputField BuildRawInput(RectTransform parent, string name, float x, float width, string current, string placeholder)");

            int create = body.IndexOf("DdUiKit.NewText(root, \"Placeholder\"", StringComparison.Ordinal);
            int phBind = body.IndexOf("field.placeholder = ph;", StringComparison.Ordinal);
            int text = body.IndexOf("field.text = current", StringComparison.Ordinal);

            Assert.True(create >= 0, "BuildRawInput 必须仍建立 \"Placeholder\" 文本（占位提示载体）");
            Assert.True(phBind >= 0, "BuildRawInput 必须显式绑定 field.placeholder = ph");
            Assert.True(text >= 0, "BuildRawInput 必须回填 field.text = current");
            Assert.True(create < text,
                "BuildRawInput 建立占位文本必须先于 field.text（旧序占位块在 text 之后 ⇒ 空值提示与真值重叠）。create="
                + create + " text=" + text);
            Assert.True(phBind < text,
                "BuildRawInput 绑定 field.placeholder 必须先于 field.text。phBind=" + phBind + " text=" + text);
        }

        // ============================================================================================
        // ④ 显式 enabled 兜底（BuildRawInput）
        // ============================================================================================
        [Fact]
        public void RawInput_ExplicitPlaceholderEnabledFollowsValue()
        {
            string body = PanelBody("private static InputField BuildRawInput(RectTransform parent, string name, float x, float width, string current, string placeholder)");

            Assert.Contains("if (ph != null) ph.enabled = string.IsNullOrEmpty(current);",
                body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // ⑤ 漏斗锁：面板内 uGUI InputField 工厂恰好 2 处（= 覆盖全部 57 个调用点，无第三处漏网工厂）
        // ============================================================================================
        [Fact]
        public void Panel_HasExactlyTwoUguiInputFactories_SoAllCallSitesAreCovered()
        {
            string src = ReadSource(PanelPath);

            int ugui = CountOf(src, "AddComponent<InputField>()");
            Assert.True(ugui == 2,
                "面板内 uGUI InputField（Text 版）工厂必须恰好 2 处（BuildControlInput / BuildRawInput），实测 "
                + ugui + " 处；新增第三处会让 placeholder 重叠修漏覆盖。");

            // 口径边界（非断言）：TMP_InputField 是另一组件（占位走 TMP 内部 m_Placeholder），不在 P0 甲最小修口径内；
            // 其工厂数量不在本锁靶面，后人不得把本锁当作「TMP 输入框也已覆盖」的证据。
        }

        private static int CountOf(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
