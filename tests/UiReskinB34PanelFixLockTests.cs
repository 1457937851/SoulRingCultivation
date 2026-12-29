using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// B34 · 修 B33 抓到的 3 个 UI 缺陷的源码护栏（真源 .scratch/mp-ui-reskin/b33-report.md §3-①②③）：
    ///   ① 演出精调「特效颜色」输入框：NewHollowImage 已拉伸铺满父节点，禁再写 localPosition=Vector3.zero
    ///      （会把 pivot 拉到父左上角原点 ⇒ 边框错位成幽灵框）；
    ///   ② 工坊模板搜索框：改 tokens 输入框口径（SearchBg 底 + InputBd 1px 边 + PhCol 占位）；
    ///   ③ 管理面板输入框：同口径 tokens 底/边，占位 NoWrap+Ellipsis，年份框加宽（120→160，加环按钮右移避开）。
    /// </summary>
    public sealed class UiReskinB34PanelFixLockTests
    {
        [Fact]
        public void TuningColorField_Border_StretchOnly_NoLocalPositionReset()
        {
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(Code("PresentationTuningPanel.cs"), "private static TMP_InputField BuildSearchField("));

            // 正向：边框仍以锚 0..1 拉伸建（NewHollowImage + InputBd 1px）
            Assert.Contains("DdUiKit.NewHollowImage(root, \"Border\", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),", body);
            Assert.Contains("UiReskin.InputBd, 4f, 1f, false);", body);
            // 反向：B33 §3-① 幽灵框根因（把 pivot 拉到父左上角原点）不得回潮
            Assert.DoesNotContain("localPosition", body);
            Assert.DoesNotContain("Vector3.zero", body);

            // 变异自证：把那句写回去 ⇒ 上面的反向断言必红
            string mutated = body.Replace("UiReskin.InputBd, 4f, 1f, false);",
                "UiReskin.InputBd, 4f, 1f, false);\n            if (fieldBorder != null) fieldBorder.rectTransform.localPosition = Vector3.zero;");
            Assert.NotEqual(body, mutated);
            Assert.Contains("localPosition", mutated);
        }

        [Fact]
        public void ForgeTemplateSearchField_UsesTokensSearchStyle_NotCardGlass()
        {
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(Code("SkillForgePanel.cs"), "private static TMP_InputField BuildSearchField("));

            Assert.Contains("UiReskin.SearchBg, DdUiKit.RoundSprite(4f)", body);
            Assert.Contains("UiReskin.InputBd, 4f, 1f, false);", body);
            Assert.Contains("UiReskin.PhCol", body);
            // 反假绿：旧低对比玻璃底（B33 实测 ~1.5:1）不得回潮
            Assert.DoesNotContain("CardGlassFill", body);

            // 变异自证：底色退回 CardGlassFill ⇒ 正向断言的 SearchBg 行必失锁
            string mutated = body.Replace("UiReskin.SearchBg, DdUiKit.RoundSprite(4f)", "NativePalette.CardGlassFill, DdUiKit.RoundSprite(3f)");
            Assert.NotEqual(body, mutated);
            Assert.DoesNotContain("UiReskin.SearchBg, DdUiKit.RoundSprite(4f)", mutated);
        }

        [Fact]
        public void AdminInputField_TokensStyle_NoWrapPlaceholder_YearFieldWidened()
        {
            string code = Code("AdminPanel.cs");
            string body = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(code, "private static TMP_InputField BuildInputField("));

            Assert.Contains("UiReskin.SearchBg, DdUiKit.RoundSprite(4f)", body);
            Assert.Contains("UiReskin.InputBd, 4f, 1f, false);", body);
            Assert.Contains("UiReskin.PhCol", body);
            Assert.Contains("textWrappingMode = TextWrappingModes.NoWrap;", body);
            Assert.Contains("overflowMode = TextOverflowModes.Ellipsis;", body);
            Assert.DoesNotContain("CardGlassFill", body);

            // 年份框加宽（120→160，占位「年份 100-999999」单行放得下）+ 加环按钮右移不压框
            Assert.Contains("\"YearField\", new Vector2(RightX, 268f), new Vector2(160f, 28f)", code);
            Assert.Contains("\"RingBtn\", \"加环\",\n                new Vector2(RightX + 170f, 268f), new Vector2(90f, 28f)", code.Replace("\r\n", "\n"));

            // 聚焦视觉失焦还原须与创建同口径（SearchBg，而非旧 PlateTop）
            string focus = SourceLockKit.StripComments(
                SourceLockKit.ExtractMethodBody(code, "private static void SetFieldFocusVisual("));
            Assert.Contains("UiReskin.SearchBg", focus);
            Assert.DoesNotContain("PlateTop", focus);
        }

        // ---------------- 助手 ----------------

        private static string Code(string fileName)
        {
            string p = Path.Combine(RepoRoot(), "src", fileName);
            return SourceLockKit.StripComments(File.ReadAllText(p).Replace("\r\n", "\n"));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
