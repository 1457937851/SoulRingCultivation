using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 兽武魂真身重做 B9 · **O-17 方法名残留「26」→29 纯命名订正**（断言早已是 29，见 B3 实核）。
    /// 钉住：B3 零波及守卫的方法名不得回潮成旧计数「26」。
    /// </summary>
    public sealed class TrueBodyReworkB9O17RenameTests
    {
        [Fact]
        public void O17_MethodName_StaleTwentySix_RenamedToTwentyNine()
        {
            string b3 = ReadSource("tests", "TrueBodyReworkB3WiringLockTests.cs");
            Assert.Contains("O17_BossMechanics29_AndSlotBindings_Untouched", b3, StringComparison.Ordinal);
            Assert.DoesNotContain("BossMechanics26", b3, StringComparison.Ordinal);
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            for (int i = 0; i < parts.Length; i++) path = Path.Combine(path, parts[i]);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
