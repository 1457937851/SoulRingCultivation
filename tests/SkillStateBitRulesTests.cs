using System;
using System.Collections.Generic;
using System.Globalization;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-13e（G43 队友技况状态位同步）· Core 纯函数锁定（提案 §6.1 T1-T10）
    // 载荷往返 / 整包丢弃 / 钳制 / 去抖心跳 / TTL / 外推 / 远端表 / 截断，全部离线可测。
    // ============================================================================================

    public sealed class SkillStateBitPayloadTests
    {
        [Fact]
        public void T1_Serialize_RoundTripsAllThreeTypes()
        {
            string c = SkillStateBitPayload.Serialize(SkillStateBitType.Channel, "CUST_A", 3, 5, 1200, 5000);
            Assert.Equal("ddcaststate1\tc\tCUST_A\t3\t5\t1200\t5000", c);
            SkillStateBitType type; string skillId; int order, slot, value, max; string error;
            Assert.True(SkillStateBitPayload.TryParse(c, out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(SkillStateBitType.Channel, type);
            Assert.Equal("CUST_A", skillId);
            Assert.Equal(3, order);
            Assert.Equal(5, slot);
            Assert.Equal(1200, value);
            Assert.Equal(5000, max);

            string h = SkillStateBitPayload.Serialize(SkillStateBitType.Charge, "CUST_B", 2, 6, 2, 4);
            Assert.Equal("ddcaststate1\th\tCUST_B\t2\t6\t2\t4", h);
            Assert.True(SkillStateBitPayload.TryParse(h, out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(SkillStateBitType.Charge, type);
            Assert.Equal("CUST_B", skillId);
            Assert.Equal(2, order);
            Assert.Equal(6, slot);
            Assert.Equal(2, value);
            Assert.Equal(4, max);

            // t 型：可序列化可解析（G45 已翻闸 ⇒ ToggleEmitEnabled=true，真发；通道/七段格式零变更）
            string t = SkillStateBitPayload.Serialize(SkillStateBitType.Toggle, "CUST_C", 1, 2, 1, 0);
            Assert.Equal("ddcaststate1\tt\tCUST_C\t1\t2\t1\t0", t);
            Assert.True(SkillStateBitPayload.TryParse(t, out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(SkillStateBitType.Toggle, type);
            Assert.Equal(1, value);
        }

        [Fact]
        public void T2_NormalizesSkillIdStripsControlCharsAndTruncates()
        {
            // 制表/换行会破坏七段布局（等于把自己的包解析成更多字段）→ 归一化阶段直接剥掉
            string text = SkillStateBitPayload.Serialize(SkillStateBitType.Channel, "CU\tST\n_A\r", 1, 2, 0, 1000);
            SkillStateBitType type; string skillId; int order, slot, value, max; string error;
            Assert.True(SkillStateBitPayload.TryParse(text, out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal("CUST_A", skillId);

            // 超长截断 64（与 SkillCastVisualPayload.MaxSkillIdLength 同源）
            string longId = new string('x', 100);
            string text2 = SkillStateBitPayload.Serialize(SkillStateBitType.Channel, longId, 1, 2, 0, 1000);
            Assert.True(SkillStateBitPayload.TryParse(text2, out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(64, skillId.Length);
        }

        [Fact]
        public void T3_RejectsMalformedPacketsWithChineseError()
        {
            SkillStateBitType type; string skillId; int order, slot, value, max; string error;

            Assert.False(SkillStateBitPayload.TryParse("", out type, out skillId, out order, out slot, out value, out max, out error));
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillStateBitPayload.TryParse("ddcastvis1\tc\tA\t1\t2\t0\t1000", out type, out skillId, out order, out slot, out value, out max, out error)); // 版本头不认
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tc\tA\t1\t2\t0", out type, out skillId, out order, out slot, out value, out max, out error)); // 段数 6
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tx\tA\t1\t2\t0\t1000", out type, out skillId, out order, out slot, out value, out max, out error)); // type 非 cht
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tc\t\t1\t2\t0\t1000", out type, out skillId, out order, out slot, out value, out max, out error)); // skill_id 空
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tc\tA\tab\t2\t0\t1000", out type, out skillId, out order, out slot, out value, out max, out error)); // order 非整数
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tc\tA\t1\t2\txyz\t1000", out type, out skillId, out order, out slot, out value, out max, out error)); // value 非整数
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tc\tA\t1\t2\t0\tnope", out type, out skillId, out order, out slot, out value, out max, out error)); // max 非整数
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void T4_ChannelClampsValueAndRejectsNonPositiveMax()
        {
            SkillStateBitType type; string skillId; int order, slot, value, max; string error;

            // max <= 0 整包丢弃（无时长的引导位无意义）
            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tc\tA\t1\t2\t0\t0", out type, out skillId, out order, out slot, out value, out max, out error));
            Assert.False(string.IsNullOrEmpty(error));

            // value 钳 [-1, max]
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\tc\tA\t1\t2\t99999\t5000", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(5000, value);
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\tc\tA\t1\t2\t-7\t5000", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(-1, value);

            // -1 = 结束哨兵（IsClear）
            Assert.True(SkillStateBitPayload.IsClear(-1));
            Assert.False(SkillStateBitPayload.IsClear(0));
        }

        [Fact]
        public void T5_ChargeClampsToSingleSourceBounds()
        {
            // 上限与 SkillCostRules.MaxCharges 同源（禁第二套数字）
            Assert.Equal(99, SkillCostRules.MaxCharges);

            SkillStateBitType type; string skillId; int order, slot, value, max; string error;
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\th\tA\t1\t2\t3\t999", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(SkillCostRules.MaxCharges, max); // max 钳 [1, 99]
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\th\tA\t1\t2\t999\t4", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(4, value); // value 钳 [0, max]
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\th\tA\t1\t2\t-3\t4", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(0, value);
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\th\tA\t1\t2\t1\t0", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.Equal(1, max); // max 下限 1
        }

        [Fact]
        public void T6_ToggleAcceptsOnlyZeroOne()
        {
            SkillStateBitType type; string skillId; int order, slot, value, max; string error;
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\tt\tA\t1\t2\t0\t0", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.True(SkillStateBitPayload.TryParse("ddcaststate1\tt\tA\t1\t2\t1\t0", out type, out skillId, out order, out slot, out value, out max, out error), error);
            Assert.False(SkillStateBitPayload.TryParse("ddcaststate1\tt\tA\t1\t2\t2\t0", out type, out skillId, out order, out slot, out value, out max, out error));
            Assert.False(string.IsNullOrEmpty(error));
        }
    }

    public sealed class SkillStateBitRulesTests
    {
        [Fact]
        public void ShouldSend_DebounceHeartbeatAndClearEdge()
        {
            // 签名不变 + 未到心跳 → false
            Assert.False(SkillStateBitRules.ShouldSend("c|A|1|5000", "c|A|1|5000", 10f, 9f));
            // 到心跳（≥2.0s）→ true
            Assert.True(SkillStateBitRules.ShouldSend("c|A|1|5000", "c|A|1|5000", 11.5f, 9f));
            // 签名变化且距上次 ≥0.25s → true
            Assert.True(SkillStateBitRules.ShouldSend("c|A|1|5000", "c|B|2|3000", 10f, 9f));
            // 变化但 <0.25s → false（去抖）
            Assert.False(SkillStateBitRules.ShouldSend("c|A|1|5000", "c|B|2|3000", 10.1f, 10f));
            // 签名由非空变空 → true（发结束包）
            Assert.True(SkillStateBitRules.ShouldSend("c|A|1|5000", "", 10f, 9f));
            // 恒空 → false（常态零包）
            Assert.False(SkillStateBitRules.ShouldSend("", "", 10f, 9f));
            // 空 → 非空 = 变化（0.25s 去抖后）
            Assert.True(SkillStateBitRules.ShouldSend("", "c|A|1|5000", 10.3f, 10f));
            Assert.False(SkillStateBitRules.ShouldSend("", "c|A|1|5000", 10.1f, 10f));
        }

        [Fact]
        public void BudgetAllows_EnforcesHardCapFourPerSecond()
        {
            Assert.True(SkillStateBitRules.BudgetAllows(0));
            Assert.True(SkillStateBitRules.BudgetAllows(3));
            Assert.False(SkillStateBitRules.BudgetAllows(4));  // 第 5 包拒绝
            Assert.False(SkillStateBitRules.BudgetAllows(99));
            Assert.Equal(4, SkillStateBitLimits.MaxPacketsPerSecondPerPlayer);
        }

        [Fact]
        public void ResolveFreshness_TtlBoundaryAndBadTimestamps()
        {
            Assert.Equal(SkillStateBitFreshness.Fresh, SkillStateBitRules.ResolveFreshness(10f, 9.9f));
            Assert.Equal(SkillStateBitFreshness.Fresh, SkillStateBitRules.ResolveFreshness(10f, 5.0001f)); // < 5s 仍新鲜
            Assert.Equal(SkillStateBitFreshness.Stale, SkillStateBitRules.ResolveFreshness(10f, 5f));      // = 5s 过期
            Assert.Equal(SkillStateBitFreshness.Stale, SkillStateBitRules.ResolveFreshness(10f, 1f));
            Assert.Equal(SkillStateBitFreshness.Stale, SkillStateBitRules.ResolveFreshness(10f, 11f));     // 时钟回退
            Assert.Equal(SkillStateBitFreshness.Stale, SkillStateBitRules.ResolveFreshness(float.NaN, 9f));
            Assert.Equal(SkillStateBitFreshness.Stale, SkillStateBitRules.ResolveFreshness(10f, float.NaN));
            Assert.Equal(SkillStateBitFreshness.Stale, SkillStateBitRules.ResolveFreshness(float.PositiveInfinity, 9f));
        }

        [Fact]
        public void ExtrapolateElapsed_NormalOverflowRollbackAndNaN()
        {
            // 正常外推：sentMs + (now - recvAt) * 1000
            float v = SkillStateBitRules.ExtrapolateElapsed(1200, 10f, 11f, 5000);
            Assert.Equal(2200f, v, 3);
            // 超 max*1.05 钳住
            Assert.Equal(5250f, SkillStateBitRules.ExtrapolateElapsed(4000, 10f, 20f, 5000), 3);
            // 时钟回退 → 返回 sentMs
            Assert.Equal(1200f, SkillStateBitRules.ExtrapolateElapsed(1200, 12f, 11f, 5000), 3);
            // NaN 安全 → sentMs 钳值
            Assert.Equal(1200f, SkillStateBitRules.ExtrapolateElapsed(1200, float.NaN, 11f, 5000), 3);
            Assert.Equal(1200f, SkillStateBitRules.ExtrapolateElapsed(1200, 10f, float.NaN, 5000), 3);
            // 负 sentMs（误用哨兵）→ 0
            Assert.Equal(0f, SkillStateBitRules.ExtrapolateElapsed(-1, 10f, 10.5f, 5000), 3);
        }

        [Fact]
        public void Signatures_SingleSourceFormats()
        {
            Assert.Equal("c|CUST_A|5|5000", SkillStateBitRules.ChannelSignature("CUST_A", 5, 5000));
            Assert.Equal("h|2|3/4", SkillStateBitRules.ChargeSegment(2, 3, 4));
        }

        [Fact]
        public void ChangedChargeOrders_DetectsValueMaxAndNewDepletedChanges()
        {
            var prev = new Dictionary<int, SkillChargeSnapshot>
            {
                { 2, new SkillChargeSnapshot { Order = 2, Remaining = 3, Max = 4 } },
                { 5, new SkillChargeSnapshot { Order = 5, Remaining = 1, Max = 2 } },
            };
            var cur = new Dictionary<int, SkillChargeSnapshot>
            {
                { 2, new SkillChargeSnapshot { Order = 2, Remaining = 2, Max = 4 } }, // 消耗 3→2
                { 5, new SkillChargeSnapshot { Order = 5, Remaining = 2, Max = 2 } }, // 回满 1→2（value=max 包）
                { 7, new SkillChargeSnapshot { Order = 7, Remaining = 1, Max = 3 } }, // 新出现且已消耗
                { 9, new SkillChargeSnapshot { Order = 9, Remaining = 5, Max = 5 } }, // 新出现但满层 → 不报
            };
            List<int> changed = SkillStateBitRules.ChangedChargeOrders(prev, cur);
            Assert.Equal(new[] { 2, 5, 7 }, changed);
        }

        [Fact]
        public void ChargeOrdersToSend_ChangeEdgeCarriesStaleCompanionsAfterHeartbeat()
        {
            // 闸门 P2-1：变化沿分支若距上次充能包 ≥ 心跳周期，必须把不在 changed 里的已消耗条目一并重发——
            // 否则高频变化的那条技每次清零全局心跳计时，另一条技永远不被重发，远端 5s TTL 过期后凭空消失。
            var changed = new List<int> { 2 };
            var depleted = new List<int> { 2, 5 };
            // 变化沿 + 未到心跳：只发变化的 order，不误带其余
            Assert.Equal(new[] { 2 }, SkillStateBitRules.ChargeOrdersToSend(changed, depleted, 10f, 9.8f));
            // 变化沿 + 已到心跳：变化的 + 其余已消耗一并重发（去重、升序）
            Assert.Equal(new[] { 2, 5 }, SkillStateBitRules.ChargeOrdersToSend(changed, depleted, 10f, 7.5f));
            // 心跳边界：恰好 2.0s = 到心跳
            Assert.Equal(new[] { 2, 5 }, SkillStateBitRules.ChargeOrdersToSend(changed, depleted, 10f, 8.0f));
            // 无变化 + 已到心跳：全量重发（= 原心跳分支语义）
            Assert.Equal(new[] { 2, 5 }, SkillStateBitRules.ChargeOrdersToSend(new List<int>(), depleted, 10f, 7.5f));
            // 无变化 + 未到心跳：空（调用方在 ShouldSend 已早退，防御形态）
            Assert.Empty(SkillStateBitRules.ChargeOrdersToSend(new List<int>(), depleted, 10f, 9.8f));
            // 变空 + 无已消耗：只发变化的（回满 value=max 包），null 防御
            Assert.Equal(new[] { 2 }, SkillStateBitRules.ChargeOrdersToSend(changed, null, 10f, 7.5f));
            Assert.Empty(SkillStateBitRules.ChargeOrdersToSend(null, null, 10f, 7.5f));
        }

        [Fact]
        public void NearestPlayers_SortsByDistanceAndTruncates()
        {
            var dist = new Dictionary<int, float>
            {
                { 10, 5f },
                { 20, 1f },
                { 30, 3f },
                { 40, 2f },
                { 50, 4f },
            };
            List<int> nearest = SkillStateBitRules.NearestPlayers(dist, SkillStateBitLimits.MaxRemotePlayersRendered);
            Assert.Equal(new[] { 20, 40, 30, 50 }, nearest); // 最近 4 个；10 被距离截断
            Assert.Equal(4, SkillStateBitLimits.MaxRemotePlayersRendered);

            Assert.Equal(new[] { 20 }, SkillStateBitRules.NearestPlayers(dist, 1));
            Assert.Empty(SkillStateBitRules.NearestPlayers(dist, 0));
            Assert.Empty(SkillStateBitRules.NearestPlayers(null, 4));
        }
    }

    public sealed class RemoteCastStateTableTests
    {
        [Fact]
        public void T10_ApplyOverwritesAndPlayersCoexist()
        {
            var table = new RemoteCastStateTable();

            // 同一玩家：引导覆盖旧值
            table.ApplyChannel(7, "A", 1, 2, 100, 5000, 10f);
            table.ApplyChannel(7, "B", 1, 2, 200, 3000, 10.5f);
            Assert.Equal(1, table.PlayerCount);
            RemotePlayerCastState st = table.Snapshot()[0];
            Assert.Equal("B", st.Channel.SkillId);
            Assert.Equal(200, st.Channel.ValueMs);

            // 同一玩家引导 + 多技能充能共存；同 order 充能覆盖
            table.ApplyCharge(7, "C1", 3, 4, 2, 4, 10f);
            table.ApplyCharge(7, "C2", 5, 6, 1, 2, 10f);
            table.ApplyCharge(7, "C1b", 3, 4, 1, 4, 10.2f);
            Assert.Equal(1, table.PlayerCount);
            Assert.Equal("C1b", st.Charges[3].SkillId); // 同 order 覆盖
            Assert.Equal("C2", st.Charges[5].SkillId);  // 不同 order 共存
            Assert.True(st.HasVisibleStateBits);

            // 第二玩家独立
            table.ApplyChannel(9, "D", 1, 2, 0, 1000, 10f);
            Assert.Equal(2, table.PlayerCount);
        }

        [Fact]
        public void T10_SweepStaleDemotesChargesAndPrunesEmptyBuckets()
        {
            var table = new RemoteCastStateTable();
            table.ApplyChannel(1, "A", 1, 2, 100, 5000, 10f);
            table.ApplyCharge(1, "C", 3, 4, 2, 4, 10f);
            table.ApplyChannel(2, "B", 1, 2, 100, 5000, 10f);

            // 6s 后（> TTL 5s）：玩家 1 引导移除、充能降级 Stale 保留；玩家 2 引导也移除 → 空桶剪除
            table.SweepStale(16f);
            var snap = table.Snapshot();
            Assert.Single(snap); // 只剩玩家 1（还有充能条目）
            Assert.Null(snap[0].Channel);
            Assert.True(snap[0].Charges[3].Stale);
            Assert.False(snap[0].HasVisibleStateBits); // Stale 充能不再算活跃

            // 重收包自动刷新鲜度
            table.ApplyCharge(1, "C", 3, 4, 1, 4, 16.5f);
            Assert.False(table.Snapshot()[0].Charges[3].Stale);
            Assert.True(table.Snapshot()[0].HasVisibleStateBits);

            // RemovePlayer / Clear 幂等
            table.RemovePlayer(1);
            table.RemovePlayer(1);
            Assert.Equal(0, table.PlayerCount);
            table.Clear();
            table.Clear();
            Assert.Empty(table.Snapshot());
        }

        [Fact]
        public void T10_SingleLayerChargeIsNoOpAndRemovesExistingEntry()
        {
            var table = new RemoteCastStateTable();
            table.ApplyCharge(1, "C", 3, 4, 2, 4, 10f);
            table.ApplyCharge(1, "C2", 5, 6, 0, 1, 10f); // max=1 单层技：不落表
            Assert.Equal("C", table.Snapshot()[0].Charges[3].SkillId);
            Assert.DoesNotContain(5, table.Snapshot()[0].Charges.Keys);

            // 同一 order 从多层改单层 → 旧条目移除；空桶（无引导无充能）→ 整桶剪除
            table.ApplyCharge(1, "C3", 3, 4, 0, 1, 10f);
            Assert.Empty(table.Snapshot());
        }
    }
}
