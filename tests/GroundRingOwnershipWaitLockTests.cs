using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// mp-client-restrict-relax（R7）：地面魂环归属等待 0.5s → 2s 的常量与源码锁。
    /// </summary>
    public sealed class GroundRingOwnershipWaitLockTests
    {
        [Fact]
        public void GroundRingOwnershipWaitSeconds_Is2s()
        {
            Assert.Equal(2f, CoopRules.GroundRingOwnershipWaitSeconds);
        }

        [Fact]
        public void SourceLock_DdPendingPackage_Begin_UsesCoreConstant_NotHalfSecond()
        {
            string src = SourceLockKit.StripComments(ReadSource("src", "CoopSyncManager.cs"));
            string begin = SourceLockKit.ExtractMethodBody(src, "public void Begin(Player player, ItemDrop drop)");
            Assert.Contains("_deadline = Time.time + CoopRules.GroundRingOwnershipWaitSeconds;", begin);
            Assert.DoesNotContain("Time.time + 0.5f", begin);
            // 超时文案不改
            Assert.Contains("归属校验超时或已被他人拾取，请重试", src);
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
