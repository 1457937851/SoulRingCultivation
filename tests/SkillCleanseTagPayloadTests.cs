using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// M8-13b1 · D2：远端 `cleanse` 丢掉 tagFilter 的行为修复（按标签精确清的载荷编解码）。
    /// 纯编解码离线可测；RPC 收发（ZPackage/ZRoutedRpc）离线不可测的部分走源码锁：
    /// 锁「新 RPC 名单独注册 + 发送端带标签 + 收到端按标签清 + 执行点真把标签传下去」。
    /// </summary>
    public sealed class SkillCleanseTagPayloadTests
    {
        [Fact]
        public void Serialize_RoundTripsScopeCountAndTags()
        {
            string text = SkillCleanseTagPayload.Serialize((int)SkillCleanseScope.Custom, 3, new[] { "burn", "slow" });
            Assert.Equal("ddcleanse1\t1\t3\tburn+slow", text);

            int scope;
            int count;
            List<string> tags;
            string error;
            Assert.True(SkillCleanseTagPayload.TryParse(text, out scope, out count, out tags, out error), error);
            Assert.Equal((int)SkillCleanseScope.Custom, scope);
            Assert.Equal(3, count);
            Assert.Equal(new[] { "burn", "slow" }, tags.ToArray());
        }

        [Fact]
        public void Serialize_NormalizesTagsThroughSingleSourceRules()
        {
            // 标签归一化/去重/通配一律走 CleanseTagRules（不另写第二套标签语法）
            string text = SkillCleanseTagPayload.Serialize((int)SkillCleanseScope.All, 0, new[] { " Burn ", "burn", "ALL", "" });

            int scope;
            int count;
            List<string> tags;
            string error;
            Assert.True(SkillCleanseTagPayload.TryParse(text, out scope, out count, out tags, out error), error);
            Assert.Equal((int)SkillCleanseScope.All, scope);
            Assert.Equal(0, count);                       // count=0 = 不限条数（与原 Apply 口径一致）
            Assert.Equal(new[] { "burn", CleanseTagRules.Wildcard }, tags.ToArray());
        }

        [Fact]
        public void TryParse_RejectsUnknownVersionBadNumbersAndEmptyTags()
        {
            int scope;
            int count;
            List<string> tags;
            string error;

            // 版本头不认：整包丢弃（不退回 scope 全清）
            Assert.False(SkillCleanseTagPayload.TryParse("ddcleanse2\t0\t0\tburn", out scope, out count, out tags, out error));
            Assert.Contains("版本", error);
            // 段数不对（旧格式/半截包）
            Assert.False(SkillCleanseTagPayload.TryParse("ddcleanse1\t0\t0", out scope, out count, out tags, out error));
            Assert.Contains("段数", error);
            // 数字不合法
            Assert.False(SkillCleanseTagPayload.TryParse("ddcleanse1\tx\t0\tburn", out scope, out count, out tags, out error));
            Assert.Contains("scope", error);
            Assert.False(SkillCleanseTagPayload.TryParse("ddcleanse1\t0\ty\tburn", out scope, out count, out tags, out error));
            Assert.Contains("count", error);
            // 空标签：拒绝（退回全清就违背本单修复本意）
            Assert.False(SkillCleanseTagPayload.TryParse("ddcleanse1\t0\t0\t", out scope, out count, out tags, out error));
            Assert.Contains("无标签", error);
            // 空串/null 不抛
            Assert.False(SkillCleanseTagPayload.TryParse(null, out scope, out count, out tags, out error));
            Assert.False(SkillCleanseTagPayload.TryParse("", out scope, out count, out tags, out error));
            // 13b2（闸门 #1）：越界 scope 也整包丢弃。旧行为是回落 SkillCleanseScope.All
            // （= 越界输入反而拿到最大权限，与 §5.2「按标签精确清、不多清无关 buff」的契约相反）。
            Assert.False(SkillCleanseTagPayload.TryParse("ddcleanse1\t9\t0\tburn", out scope, out count, out tags, out error));
            Assert.Contains("越界", error);
            Assert.False(SkillCleanseTagPayload.TryParse("ddcleanse1\t-1\t0\tburn", out scope, out count, out tags, out error));
            Assert.Contains("越界", error);
            // 边界值仍合法（枚举两端）
            Assert.True(SkillCleanseTagPayload.TryParse("ddcleanse1\t2\t0\tburn", out scope, out count, out tags, out error), error);
            Assert.Equal((int)SkillCleanseScope.Vanilla, scope);
        }

        [Fact]
        public void Serialize_EmptyTagListProducesUnparsableByIdesign()
        {
            // 发送端本不该在没有标签时走新 RPC（会退回旧 scope 全清），这里钉住「空标签集 → 解析失败」
            string text = SkillCleanseTagPayload.Serialize((int)SkillCleanseScope.All, 0, null);
            int scope;
            int count;
            List<string> tags;
            string error;
            Assert.False(SkillCleanseTagPayload.TryParse(text, out scope, out count, out tags, out error));
        }

        // ============================================================================================
        // 源码锁（宿主层 RPC 收发离线不可测）
        // ============================================================================================

        [Fact]
        public void SourceLock_TaggedCleanseRpcRegisteredAndConsumed()
        {
            string coop = File.ReadAllText(Path.Combine(RepoRoot(), "src", "CoopSyncManager.cs"));

            // 新 RPC 名单独注册一次（不扩 DdCleanseAllyEx 的参数表：旧端只发两参 → 新端读字符串会抛）
            Assert.Equal(1, CountOf(coop, "Register<ZPackage>(RpcCleanseAllyTags, RPC_CleanseAllyTags)"));
            Assert.Equal(1, CountOf(coop, "Register<int, int>(\"DdCleanseAllyEx\", RPC_CleanseAllyEx)"));  // 旧 RPC 原样保留
            Assert.Contains("public const string RpcCleanseAllyTags = \"DdCleanseAllyTags\";", coop);

            // 发送端：有标签走新 RPC，没标签退回旧 RPC（缺省=旧行为）
            Assert.Contains("SkillCleanseTagPayload.Serialize(SkillCleanseScopeWire.ToRaw(scope), count, tagFilter)", coop);
            Assert.Contains("if (tagFilter == null || tagFilter.Count == 0)", coop);

            // 接收端：按标签精确清（传给 SkillCleanse.Apply 的第 4 参），解析失败整包丢弃
            Assert.Contains("SkillCleanse.Apply(p, scope, count, tags)", coop);
            Assert.Contains("SkillCleanseTagPayload.TryParse(pkg.ReadString()", coop);
            Assert.Contains("包不可用，已丢弃", coop);
        }

        /// <summary>
        /// R3a2：`cleanse_tag` 生产者已删 ⇒ 执行端两处调用恒传 null（按 scope 全清 = 旧路径）。
        /// 线上形状（SkillCleanseTagPayload）与收端按标签驱散能力**保留**（无生产者，归 R4 一并收口）。
        /// </summary>
        [Fact]
        public void SourceLock_CleanseCallerPassesNullTagFilter()
        {
            string executor = File.ReadAllText(Path.Combine(RepoRoot(), "src", "SkillPayloadExecutor.cs"));
            Assert.Contains("CoopSyncManager.SendCleanseAlly(peer, p.CleanseScope, p.Count, null);", executor);
            Assert.Contains("SkillCleanse.Apply(ally, p.CleanseScope, p.Count, null)", executor);
            Assert.DoesNotContain("sem.HasCleanseTags", executor);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int at = 0;
            while (true)
            {
                int hit = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (hit < 0) return count;
                count++;
                at = hit + needle.Length;
            }
        }
    }
}
