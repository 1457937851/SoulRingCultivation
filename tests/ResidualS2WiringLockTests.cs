using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // R-s2「残留小单·B 类（面板）」5 commit（s2a-s2e）源码接线锁 + Core 纯函数测。
    //   s2a 切载体清 delivery_params（RebuildParamDictFor 接线 + 顺序契约）
    //   s2b 行级「缺：X」刷新滞后（ApplyRequiredRowHint 双向 + 提交回调补调）
    //   s2c 下拉视口裁切（SkillForgeDropdownMetrics.ListHeight 逐 n 不裁）
    //   s2d 黑剑 vs 剑文案（dd_setsoul 回显基础名 + 当前外观）
    //   s2e 面板红色诊断行（SkillForgeLibraryStore 只读出口 + 面板红字行接线）
    // 全部只读源码文本 / 纯函数，不消费进程级静态状态 ⇒ 无需 [Collection]。
    // ============================================================================================
    public sealed class ResidualS2WiringLockTests
    {
        [Fact]
        public void MetaEnumDropdown_RebuildsParamDictAfterSwitch()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery", panel);
            Assert.Contains("SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Targeting", panel);

            int rb = panel.IndexOf("SkillForgeEditing.RebuildParamDictFor(def, SkillForgeCardKind.Delivery", StringComparison.Ordinal);
            Assert.True(rb > 0, "切载体写回调缺 RebuildParamDictFor 接线");
            int afterEdit = panel.LastIndexOf("AfterEdit(def, null);", rb, StringComparison.Ordinal);
            int rebuildLint = panel.IndexOf("RebuildLint();", rb, StringComparison.Ordinal);
            Assert.True(afterEdit >= 0 && afterEdit < rb, "RebuildParamDictFor 必须在 AfterEdit（撤销快照）之后");
            Assert.True(rebuildLint > rb, "RebuildLint 必须在 RebuildParamDictFor 之后（清键后才报真实红）");
        }

        [Fact]
        public void ApplyRequiredRowHint_ClearsStaleMissingHint()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("StartsWith(SkillForgeRequiredHints.MissingPrefix", panel);
        }

        [Fact]
        public void CommitCallbacks_RefreshRequiredRowHintAfterLint()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            int onCommit = panel.IndexOf("private static void OnControlCommit", StringComparison.Ordinal);
            Assert.True(onCommit > 0, "OnControlCommit 不存在");
            int hint = panel.IndexOf("ApplyRequiredRowHint(row);", onCommit, StringComparison.Ordinal);
            int commitEnd = panel.IndexOf("private static void SetRowError", onCommit, StringComparison.Ordinal);
            Assert.True(hint > onCommit && hint < commitEnd, "OnControlCommit 提交回调缺 ApplyRequiredRowHint");
        }

        [Fact]
        public void DropdownListHeight_NoStaticClippingBelowCap()
        {
            for (int n = 1; n <= 7; n++)
            {
                float viewport = SkillForgeDropdownMetrics.ViewportHeight(n);
                float content = SkillForgeDropdownMetrics.ContentHeight(n);
                Assert.True(viewport >= content, "n=" + n + " 静止态被裁：viewport=" + viewport + " < content=" + content);
            }
        }

        [Fact]
        public void DropdownListHeight_CapsAndReliesOnScrollAboveCap()
        {
            for (int n = 8; n <= 12; n++)
            {
                Assert.Equal(SkillForgeDropdownMetrics.Cap, SkillForgeDropdownMetrics.ListHeight(n));
            }
            Assert.Equal(196f, SkillForgeDropdownMetrics.ListHeight(7));
            Assert.Equal(184f, SkillForgeDropdownMetrics.ViewportHeight(7));
            Assert.Equal(184f, SkillForgeDropdownMetrics.ContentHeight(7));
        }

        [Fact]
        public void SetSoulEcho_UsesBaseNameAndAppearanceHint()
        {
            string cc = ReadSource("src/ConsoleCommands.cs");
            Assert.Contains("def.Name + \"（\" + def.Category", cc);
            Assert.Contains("当前外观：\" + s.SoulName", cc);
        }

        [Fact]
        public void LibraryStore_ExposesRejectSummaryExits()
        {
            string store = ReadSource("src/SkillForgeLibraryStore.cs");
            Assert.Contains("public static string LastRejectSummary { get; private set; }", store);
            Assert.Contains("public static int LastRejectCount { get; private set; }", store);
        }

        [Fact]
        public void Panel_WiresRejectRowToStoreSummary()
        {
            string panel = ReadSource("src/SkillForgePanel.cs");
            Assert.Contains("SkillForgeLibraryStore.LastRejectSummary", panel);
            Assert.Contains("RefreshLibraryRejectRow", panel);
            Assert.Contains("LibraryRejectBtn", panel);
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
