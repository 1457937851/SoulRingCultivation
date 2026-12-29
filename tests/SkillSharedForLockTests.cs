using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 机制补齐波批 2 · B2-2 源码锁（4 例）：池装配展开点唯一 + 宿主零判据 + 哨兵字面量单源 + 旁表不复制。
    ///
    /// 为什么这些必须是源码锁：它们锁的都是「**只能有一份**」的结构性事实，行为用例可以在「多写了一份」
    /// 的情况下全绿（例如宿主自己再写一遍按 WuhunId 的过滤，走它自己构造的那条链时结果一样）。
    /// 靶面全部在 <see cref="SourceLockKit.StripComments"/> 之后取（注释不参与断言；`EntriesForWuhun` 的
    /// XML 注释里就写着 Plans / WuhunId 这些词，不剥注释会假红）。
    /// </summary>
    public sealed class SkillSharedForLockTests
    {

        /// <summary>
        /// 锁②：宿主**零读** `<c>SharedFor</c>`（`SkillSystem.cs` 内 `.SharedFor` 出现 0 次）。
        /// 共享展开是 Core 纯函数的事；宿主若自己读列表就是第二份判据（拼写/去空白/去重各写一遍必然分叉）。
        /// </summary>
        [Fact]
        public void Lock_HostDoesNotReadSharedFor()
        {
            string host = StripComments(ReadSource("src/SkillSystem.cs"));
            Assert.Equal(0, CountOccurrences(host, ".SharedFor"));
            // 反向锚：Core 的池装配函数确实读了它（否则本锁会因「键根本没被消费」而假绿）
            string core = StripComments(ReadSource("src/Core/SkillCatalog.cs"));
            string expand = SourceLockKit.ExtractMethodBody(core, "public static List<SkillGrantEntry> EntriesForWuhun(");
            Assert.Contains("SharedForContains(e.SharedFor, wuhunId)", expand);
        }

        /// <summary>
        /// 锁③（R2 审察 m9）：`src/` 内带引号的 <c>"shared"</c> 字面量命中文件 ⊆ {<c>src/Core/SkillDefV3.cs</c>}
        /// 且**只出现 1 次**（即 <see cref="SkillDefV3Wire.SharedWuhunId"/> 自身）。
        /// 诊断/人话文案必须拼常量：写成字面量就会被本锁抓住（同时也防「拼错成另一个哨兵值」）。
        /// </summary>
        [Fact]
        public void Lock_SharedSentinelLiteral_SingleSource()
        {
            string root = Path.Combine(RepoRoot(), "src");
            var files = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories);
            Assert.NotEmpty(files);

            var hitFiles = new List<string>();
            int total = 0;
            for (int i = 0; i < files.Length; i++)
            {
                string text = StripComments(File.ReadAllText(files[i], new UTF8Encoding(false)));
                int n = CountOccurrences(text, "\"shared\"");
                if (n == 0) continue;
                hitFiles.Add(Path.GetFileName(files[i]));
                total += n;
            }

            Assert.Equal(new[] { "SkillDefV3.cs" }, hitFiles.ToArray());
            Assert.Equal(1, total);
        }

        /// <summary>
        /// 锁④（R2 审察 M4）：`CustomEntriesOf` 与 `EntriesForWuhun` **两函数体均不含 `Plans`**。
        /// 计划表按 `skill_id` 唯一（同批重复会被 <see cref="SkillCustomPlanRegistry"/> 拒收 = T17），
        /// 共享展开只允许发生在**抽签池条目**这一层。变异 M2-3（在展开函数里把 Plans 派生条目并进返回值）必须让本锁红。
        /// </summary>
        [Fact]
        public void Lock_ExpansionNeverCopiesPlans()
        {
            string host = StripComments(ReadSource("src/SkillSystem.cs"));
            string hostBody = SourceLockKit.ExtractMethodBody(host, "private static List<SkillGrantEntry> CustomEntriesOf(");
            Assert.DoesNotContain("Plans", hostBody);

            string core = StripComments(ReadSource("src/Core/SkillCatalog.cs"));
            string expand = SourceLockKit.ExtractMethodBody(core, "public static List<SkillGrantEntry> EntriesForWuhun(");
            Assert.DoesNotContain("Plans", expand);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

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
