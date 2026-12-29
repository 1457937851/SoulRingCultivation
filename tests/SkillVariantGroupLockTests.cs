using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波批 2 · B2-1 源码锁（4 例）：判据单源 + 四处扫描接入 + 宿主接线 + 库级门唯一入口。
    ///
    /// 为什么这些必须是源码锁而不是行为用例：本项目的三大断环根因是「写了没人调」「四处各写一份」「判据分叉」——
    /// 它们都能在行为用例全绿的同时静默存在（行为用例只走它自己构造的那条链）。
    /// 锁全部在 <see cref="SourceLockKit.StripComments"/> 之后取靶面（注释不参与断言，防「注释里有、代码里没有」假绿）。
    /// </summary>
    public sealed class SkillVariantGroupLockTests
    {
        /// <summary>
        /// 锁①：`BuildRandomCandidates` 函数体内 `Selectable(` 恰好 4 次（三层回退 + 招牌各一次）、
        /// `PlanRerollSupplement` 函数体内 ≥1 次 —— 任一处漏改都会在该层把同组兄弟捡回来。
        /// </summary>
        [Fact]
        public void Lock_CandidateScans_AllUseSelectable()
        {
            string src = StripComments(ReadSource("src/Core/SkillCatalog.cs"));
            string buildBody = SourceLockKit.ExtractMethodBody(src, "public static List<SkillGrantEntry> BuildRandomCandidates(");
            string planBody = SourceLockKit.ExtractMethodBody(src, "public static List<SkillGrantEntry> PlanRerollSupplement(");

            Assert.Equal(4, CountOccurrences(buildBody, "Selectable("));
            // 四处都是「否定后 continue」，不再有裸 Learned(isLearned, d) 直判（旧写法的残留痕迹）
            Assert.Equal(4, CountOccurrences(buildBody, "if (!Selectable("));
            Assert.Equal(0, CountOccurrences(buildBody, "Learned(isLearned, d)"));
            Assert.True(CountOccurrences(planBody, "Selectable(") >= 1, "补发的招牌分支必须走同一个 Selectable");
            // 固定技那一支**只**判已学（组互斥不适用于必定技，T5）：恰好 1 次裸 Learned，禁被改成 Selectable
            Assert.Equal(1, CountOccurrences(planBody, "Learned(isLearned, e)"));
        }

        /// <summary>
        /// 锁②：`InBlockedGroup` 全仓**定义 1 处**、调用 1 处（只在 `Selectable` 内），
        /// 且宿主 `SkillSystem.cs` 出现 **0** 次（宿主只经 `BlockedGroupsOf` 派生集合，禁在宿主另写一份判据）。
        /// </summary>
        [Fact]
        public void Lock_InBlockedGroup_SingleSource()
        {
            var files = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(files);
            int definitions = 0;
            int calls = 0;
            for (int i = 0; i < files.Length; i++)
            {
                string text = StripComments(File.ReadAllText(files[i], new UTF8Encoding(false)));
                definitions += CountOccurrences(text, "bool InBlockedGroup(");
                calls += CountOccurrences(text, "InBlockedGroup(");
            }
            Assert.Equal(1, definitions);
            Assert.Equal(2, calls);   // 定义 1 + Selectable 内调用 1

            string host = StripComments(ReadSource("src/SkillSystem.cs"));
            Assert.Equal(0, CountOccurrences(host, "InBlockedGroup("));
        }

        /// <summary>
        /// 锁③：宿主两处接线（授予 + 补发）各派生一次组占用，且两个调用点都把 `blockedGroups` 作为实参传到底；
        /// 另锁库级 lint 只有**一个入口**（定义 1 处、执行面 2 处：入池门 + LintSet 整库视图）。
        /// </summary>
        [Fact]
        public void Lock_HostWiring_BothPathsAndLibraryGate()
        {
            string host = StripComments(ReadSource("src/SkillSystem.cs"));
            Assert.Equal(2, CountOccurrences(host, "BlockedGroupsOf("));

            string buildCall = CallText(host, "SkillGrantRules.BuildRandomCandidates(");
            Assert.Contains("blockedGroups", buildCall);
            string planCall = CallText(host, "SkillGrantRules.PlanRerollSupplement(");
            Assert.Contains("blockedGroups", planCall);

            // 库级门：LintLibrary 定义 1 处；调用面 3 处 = ApplyLibraryLint 入池门 + LintSet 整库视图
            // + LibraryIssuesOf 编辑器整库视图（批 B · 件 1 新增：面板四条保存/预览路径按归属取库级红黄）
            var coreFiles = Directory.GetFiles(Path.Combine(RepoRoot(), "src", "Core"), "*.cs", SearchOption.AllDirectories);
            int definitions = 0;
            int uses = 0;
            for (int i = 0; i < coreFiles.Length; i++)
            {
                string text = StripComments(File.ReadAllText(coreFiles[i], new UTF8Encoding(false)));
                definitions += CountOccurrences(text, "public static List<SkillLibraryIssue> LintLibrary(");
                uses += CountOccurrences(text, "LintLibrary(");
            }
            Assert.Equal(1, definitions);
            Assert.Equal(4, uses);   // 定义 1 + 三个执行面各 1
        }

        /// <summary>
        /// 锁④（B1 单源锁）：`BlockedGroupsOf` 函数体内必须调 `SkillLearnedGate.Classify(` **恰好 1 次**，
        /// 且**不得**出现 `.SkillId`（= 禁止回退成「按 skill_id 回查池条目」的 R1 实现）。
        /// 与已学门同一判据是「改名保名 / 旧档无 id」两条路径仍能占组的唯一保证。
        /// </summary>
        [Fact]
        public void Lock_BlockedGroupsOf_DerivesViaLearnedGateOnly()
        {
            string src = StripComments(ReadSource("src/Core/SkillCatalog.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "public static HashSet<string> BlockedGroupsOf(");

            Assert.Equal(1, CountOccurrences(body, "SkillLearnedGate.Classify("));
            Assert.Equal(0, CountOccurrences(body, ".SkillId"));
            // 反向锚：判据确实落在「非 New」上（!= New；写成 == New 会把语义整个翻过来）
            Assert.Contains("SkillLearnedGate.Classify(e, learnedKeys) != LearnedGateOutcome.New", body);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>取一次调用的实参文本：从锚点起向后取一段定长窗口（够覆盖多行实参，含嵌套 delegate）。</summary>
        private static string CallText(string src, string anchor)
        {
            int start = src.IndexOf(anchor, StringComparison.Ordinal);
            Assert.True(start >= 0, "找不到调用点：" + anchor);
            int length = Math.Min(400, src.Length - start);
            Assert.True(length > anchor.Length, "调用点后面没有内容：" + anchor);
            return src.Substring(start, length);
        }

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int idx = 0;
            while ((idx = text.IndexOf(needle, idx, StringComparison.Ordinal)) >= 0)
            {
                n++;
                idx += needle.Length;
            }
            return n;
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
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
