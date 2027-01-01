using System;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// mp-client-restrict-relax（R5）：他人传送超限回人话（RateLimited 码 → DescribeReason + 回执载荷往返 + 源码锁）。
    /// </summary>
    public sealed class TeleportRateLimitNoticeTests
    {
        [Fact]
        public void RateLimited_ReasonCode_Value4_And_HumanText()
        {
            Assert.Equal(4, (int)SkillTeleportReasonCode.RateLimited);
            Assert.Equal("传送请求过于频繁，请稍后再试",
                SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.RateLimited, null));
            Assert.Equal("传送请求过于频繁，请稍后再试：x",
                SkillTeleportRules.DescribeReason((int)SkillTeleportReasonCode.RateLimited, "x"));
        }

        [Fact]
        public void RateLimited_ReceiptPayload_RoundTrips()
        {
            string text = SkillTeleportTargetsResultPayload.Serialize((int)SkillTeleportReasonCode.RateLimited, "");
            int code;
            string detail;
            string error;
            Assert.True(SkillTeleportTargetsResultPayload.TryParse(text, out code, out detail, out error), error);
            Assert.Equal((int)SkillTeleportReasonCode.RateLimited, code);
            Assert.Equal("", detail);
            // 旧包越界码仍拒（999 不变）
            Assert.False(SkillTeleportTargetsResultPayload.TryParse("ddtportr1\t999\tx", out code, out detail, out error));
        }

        [Fact]
        public void SourceLock_OnRpcRequest_RateLimitBranch_SendsRateLimitedReceipt()
        {
            string src = StripComments(ReadSource("src", "SkillTeleportRuntime.cs"));
            string body = SourceLockKit.ExtractMethodBody(src, "public static void OnRpcRequest(long sender, ZPackage pkg)");
            int admit = body.IndexOf("if (!SkillRateLimitRules.Admit(", StringComparison.Ordinal);
            Assert.True(admit > 0, "OnRpcRequest 限速判定不见了");
            string branch = SourceLockKit.ExtractBracedBlockAfter(body, "if (!SkillRateLimitRules.Admit(", "限速分支");
            Assert.Contains("SendResult(sender,", branch);
            Assert.Contains("SkillTeleportReasonCode.RateLimited", branch);
            Assert.Contains("DdGovernanceAudit.Log(\"teleport_request_rejected\"", branch);
        }

        [Fact]
        public void DeliverDriftTolerance_Is2m_And_LocalRecheckUsesCoreConstant()
        {
            Assert.Equal(2f, SkillTeleportRules.DeliverDriftToleranceMeters);
            Assert.Equal(2.5f, SkillTeleportRules.SwapCasterDriftToleranceMeters);
            string src = StripComments(ReadSource("src", "SkillTeleportRuntime.cs"));
            string recheck = SourceLockKit.ExtractMethodBody(src, "private static bool LocalRecheckPasses(");
            Assert.Contains("SkillTeleportRules.DeliverDriftToleranceMeters", recheck);
            Assert.DoesNotContain(": 1f;", recheck);
        }

        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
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
