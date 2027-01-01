using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// mp-client-restrict-relax（R1 / R3 / R8）：客机限制放宽批的纯规则真值表 + 服务端 reqId 幂等备忘表全测。
    /// （源码锁面见 WorldMutationRuntimeLockTests.ClientRelax_Lock_*。）
    /// </summary>
    public sealed class WorldMutationClientRelaxTests
    {
        // ---------------- R1：只算强超时 + 阈值 6 + 自检 ----------

        [Fact]
        public void ShouldCountChannelFailure_OnlyStrongTimeoutCounts()
        {
            // 只有「强 op 且超时」计入通道失败；业务拒绝（timeout=false）与弱上报都不计。
            Assert.True(WorldMutationClientRules.ShouldCountChannelFailure(false, true));
            Assert.False(WorldMutationClientRules.ShouldCountChannelFailure(false, false));
            Assert.False(WorldMutationClientRules.ShouldCountChannelFailure(true, true));
            Assert.False(WorldMutationClientRules.ShouldCountChannelFailure(true, false));
        }

        [Fact]
        public void ChannelFailureThreshold_And_SelfCheckConstants()
        {
            Assert.Equal(6, WorldMutationClientRules.MaxConsecutiveFailures);
            Assert.False(WorldMutationClientRules.ReachesChannelReadOnly(5));
            Assert.True(WorldMutationClientRules.ReachesChannelReadOnly(6));
            // 自检窗 = 超时 × 2 = 24s
            Assert.Equal(WorldMutationClientRules.TimeoutSeconds * 2f, WorldMutationClientRules.ReadOnlySelfCheckSeconds);
            Assert.Equal(24f, WorldMutationClientRules.ReadOnlySelfCheckSeconds);
            Assert.False(string.IsNullOrWhiteSpace(WorldMutationClientRules.ChannelSelfCheckPromptZh));
            Assert.NotEqual(WorldMutationClientRules.ChannelReadOnlyPromptZh, WorldMutationClientRules.ChannelSelfCheckPromptZh);
            Assert.NotEqual(WorldMutationClientRules.TimeoutPromptZh, WorldMutationClientRules.ChannelSelfCheckPromptZh);
        }

        [Fact]
        public void OriginalShouldCountFailureSignatureKept_WeakOnly()
        {
            // 原签名保留不变（弱权威上报不计失败）
            Assert.True(WorldMutationClientRules.ShouldCountFailure(false));
            Assert.False(WorldMutationClientRules.ShouldCountFailure(true));
        }

        // ---------------- R3：超时重发判据 ----------

        [Fact]
        public void ShouldResendAfterTimeout_TruthTable()
        {
            Assert.Equal(2, WorldMutationClientRules.MaxTimeoutRetries);
            Assert.True(WorldMutationClientRules.ShouldResendAfterTimeout(0));
            Assert.True(WorldMutationClientRules.ShouldResendAfterTimeout(1));
            Assert.False(WorldMutationClientRules.ShouldResendAfterTimeout(2));
            Assert.False(WorldMutationClientRules.ShouldResendAfterTimeout(3));
        }

        // ---------------- R3：服务端 reqId 幂等备忘表 ----------

        private static WorldMutationAckMemo Memo(long reqId, bool ok = true, WorldMutationErrorCode code = WorldMutationErrorCode.None)
        {
            return new WorldMutationAckMemo
            {
                ReqId = reqId,
                Ok = ok,
                Code = code,
                ErrZh = ok ? "" : "err-" + reqId,
                ProfileJson = "{\"p\":" + reqId + "}",
                FoodJson = "{}",
                GrowthJson = "{}"
            };
        }

        [Fact]
        public void AckMemoTable_RecordTryGet_RoundTrip_And_Clear()
        {
            var t = new WorldMutationAckMemoTable();
            WorldMutationAckMemo memo = Memo(7L, false, WorldMutationErrorCode.ParamInvalid);
            t.Record(100L, memo);
            WorldMutationAckMemo got;
            Assert.True(t.TryGet(100L, 7L, out got));
            Assert.Same(memo, got);
            Assert.False(got.Ok);
            Assert.Equal(WorldMutationErrorCode.ParamInvalid, got.Code);
            Assert.Equal("err-7", got.ErrZh);
            Assert.False(t.TryGet(100L, 8L, out got));
            Assert.Null(got);
            Assert.False(t.TryGet(999L, 7L, out got));
            Assert.Equal(1, t.Count);
            t.Clear();
            Assert.Equal(0, t.Count);
            Assert.False(t.TryGet(100L, 7L, out got));
        }

        [Fact]
        public void AckMemoTable_MaxEntriesPerSender_FifoEvictsOldest()
        {
            var t = new WorldMutationAckMemoTable();
            Assert.Equal(16, WorldMutationAckMemoTable.MaxEntriesPerSender);
            for (long i = 1; i <= WorldMutationAckMemoTable.MaxEntriesPerSender; i++) t.Record(1L, Memo(i));
            WorldMutationAckMemo got;
            Assert.Equal(WorldMutationAckMemoTable.MaxEntriesPerSender, t.Count);
            Assert.True(t.TryGet(1L, 1L, out got));

            // 第 17 条 ⇒ 淘汰最老的 reqId=1
            t.Record(1L, Memo(17L));
            Assert.Equal(WorldMutationAckMemoTable.MaxEntriesPerSender, t.Count);
            Assert.False(t.TryGet(1L, 1L, out got));
            Assert.True(t.TryGet(1L, 2L, out got));
            Assert.True(t.TryGet(1L, 17L, out got));
        }

        [Fact]
        public void AckMemoTable_SameReqIdOverwrite_DoesNotGrow_OrMoveFifoOrder()
        {
            var t = new WorldMutationAckMemoTable();
            for (long i = 1; i <= WorldMutationAckMemoTable.MaxEntriesPerSender; i++) t.Record(1L, Memo(i));
            // 覆盖已有 reqId=3：不新增、不改变淘汰顺序
            WorldMutationAckMemo replacement = Memo(3L, false, WorldMutationErrorCode.ServerInternal);
            t.Record(1L, replacement);
            Assert.Equal(WorldMutationAckMemoTable.MaxEntriesPerSender, t.Count);
            WorldMutationAckMemo got;
            Assert.True(t.TryGet(1L, 3L, out got));
            Assert.Same(replacement, got);

            // 再来一个新 reqId ⇒ 仍淘汰最老的 1（3 没有被重排到队尾）
            t.Record(1L, Memo(100L));
            Assert.False(t.TryGet(1L, 1L, out got));
            Assert.True(t.TryGet(1L, 3L, out got));
            Assert.Equal(WorldMutationAckMemoTable.MaxEntriesPerSender, t.Count);
        }

        [Fact]
        public void AckMemoTable_DifferentSenders_Isolated()
        {
            var t = new WorldMutationAckMemoTable();
            t.Record(1L, Memo(5L));
            t.Record(2L, Memo(5L, false, WorldMutationErrorCode.RateLimited));
            WorldMutationAckMemo a, b;
            Assert.True(t.TryGet(1L, 5L, out a));
            Assert.True(t.TryGet(2L, 5L, out b));
            Assert.NotSame(a, b);
            Assert.True(a.Ok);
            Assert.False(b.Ok);
            Assert.Equal(WorldMutationErrorCode.RateLimited, b.Code);
            Assert.Equal(2, t.Count);
            // 一个 sender 灌满 16 条不影响另一个 sender 的同号 reqId
            for (long i = 100; i < 100 + WorldMutationAckMemoTable.MaxEntriesPerSender; i++) t.Record(1L, Memo(i));
            Assert.False(t.TryGet(1L, 5L, out a));
            Assert.True(t.TryGet(2L, 5L, out b));
        }

        [Fact]
        public void AckMemoTable_NullMemoIgnored()
        {
            var t = new WorldMutationAckMemoTable();
            t.Record(1L, null);
            Assert.Equal(0, t.Count);
        }

        // ---------------- R8：ProfileSync 周期重试常量 ----------

        [Fact]
        public void ProfileSyncRetryConstants()
        {
            Assert.Equal(15f, WorldMutationClientRules.ProfileSyncRejectedRetrySeconds);
            Assert.False(string.IsNullOrWhiteSpace(WorldMutationClientRules.ProfileSyncRetryHintZh));
            Assert.NotEqual(WorldMutationClientRules.ChannelReadOnlyPromptZh, WorldMutationClientRules.ProfileSyncRetryHintZh);
        }
    }
}
