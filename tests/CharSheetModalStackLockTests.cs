using System;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// T0 源码锁（mp-ui-relayout · spec C1）：charsheet 全系（宿主 + 三个子视图）**禁进 UiModalStack**。
    ///
    /// 口径（尘 2026-12-16 端内证实）：「看属性面板不阻止任何按键，只有子页面才阻止」——
    /// CraftingTabHost（charsheet 宿主）不进 UiModalStack；一旦有人把 charsheet 塞进模态栈，
    /// UiModalStack.IsAnyOpen 对所有热键门（HotkeyGatingRules.SuppressGameHotkeys）与
    /// CombatPatches.PatchCombatTakeInput 都会变成 true ⇒ 看属性面板时全热键与原版战斗输入被误抑制。
    ///
    /// 判据：四文件**去注释后**源码零 `UiModalStack` 引用（注释里允许提及，锁只钉代码）。
    /// 去注释走全仓单源 SourceLockKit.StripComments（不认字符串/字面量里的注释符只是它的已知口径；
    /// 这里另有自证 Fact 钉住「注释被剔、字符串字面量保留」）。
    /// </summary>
    public sealed class CharSheetModalStackLockTests
    {
        private const string ModalStackToken = "UiModalStack";

        // InlineData：src/ 下相对文件名 + 该文件自己的类声明（自证读对了文件、去注释没把代码本体吃空）
        [Theory]
        [InlineData("CraftingTabHost.cs", "public class CraftingTabHost")]
        [InlineData("CraftingTabAppearanceView.cs", "public sealed class CraftingTabAppearanceView")]
        [InlineData("CraftingTabBoneView.cs", "public static class CraftingTabBoneView")]
        [InlineData("CraftingTabStatsView.cs", "public sealed class CraftingTabStatsView")]
        public void CharSheetFiles_StrippedSource_HasNoUiModalStackReference(string fileName, string classDeclaration)
        {
            string raw = ReadSource("src", fileName);
            Assert.False(string.IsNullOrWhiteSpace(raw), "源文件为空：" + fileName);
            Assert.Contains(classDeclaration, raw, StringComparison.Ordinal);

            string code = SourceLockKit.StripComments(raw);
            Assert.False(string.IsNullOrWhiteSpace(code), "去注释后源码为空：" + fileName);
            // 去注释不能把代码本体吃掉（防 StripComments 行为回归造成假绿）
            Assert.Contains(classDeclaration, code, StringComparison.Ordinal);
            Assert.DoesNotContain(ModalStackToken, code, StringComparison.Ordinal);
        }

        // 锁内核自证：StripComments 真的剔掉注释里出现的 UiModalStack（含行注释/块注释），
        // 同时把字符串字面量里的同名字样原样留下（防两个方向相反的假绿/假红）
        [Fact]
        public void StripComments_Sanity_RemovesCommentMentions_KeepsStringLiterals()
        {
            string sample =
                "// UiModalStack line-comment mention\n" +
                "/* UiModalStack block-comment mention */\n" +
                "var a = \"UiModalStack\";\n";
            string code = SourceLockKit.StripComments(sample);
            Assert.DoesNotContain("line-comment mention", code, StringComparison.Ordinal);
            Assert.DoesNotContain("block-comment mention", code, StringComparison.Ordinal);
            Assert.Contains("\"UiModalStack\"", code, StringComparison.Ordinal);
            Assert.Equal(1, CountOccurrences(code, ModalStackToken));
        }

        private static int CountOccurrences(string text, string needle)
        {
            int count = 0;
            int i = 0;
            while (true)
            {
                int idx = text.IndexOf(needle, i, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                i = idx + needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
