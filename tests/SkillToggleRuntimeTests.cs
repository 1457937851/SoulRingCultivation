using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G45 开关技 · G27-C1 片：开关态账本（<see cref="SkillToggleRuntime"/>）。
    ///
    /// 锁面：键口径（owner instance id + skillId，order 只作退 CD 写回参数）、Enter/Exit 幂等、
    /// 快照拷贝与 LastSeen 刷新、drain 拍子（到点才收、卡帧不补扣）、三条清场（单键/单玩家/全表）、
    /// 容量三闸（单玩家上限 / 全表上限 / 陈旧回收）。
    ///
    /// 静态面：账本是进程级静态表 ⇒ 归 "StaticRuntimeState" 串行域，每个用例后清场。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillToggleRuntimeTests : IDisposable
    {
        public void Dispose()
        {
            SkillToggleRuntime.ClearAll();
        }

        // ============================================================================================
        // 一、进入 / 查询 / 退出
        // ============================================================================================

        [Fact]
        public void Enter_RecordsState_AndIsActive()
        {
            Assert.False(SkillToggleRuntime.IsActive(1, "CUST_A"));
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 3, "W01", 100f));
            Assert.True(SkillToggleRuntime.IsActive(1, "CUST_A"));
            Assert.Equal(1, SkillToggleRuntime.Count);

            SkillToggleState st;
            Assert.True(SkillToggleRuntime.TryGet(1, "CUST_A", out st));
            Assert.Equal("CUST_A", st.SkillId);
            Assert.Equal(3, st.Order);
            Assert.Equal("W01", st.SoulId);
            Assert.Equal(100f, st.ActivatedAt);
            Assert.Equal(101f, st.NextDrainAt);   // 首拍 = 开启 + 1s
            Assert.Equal(0, st.DrainTicks);
            Assert.Equal(100f, st.LastSeenAt);
        }

        [Fact]
        public void Key_IsOwnerPlusSkillId_NotOrder()
        {
            // 同玩家同 order 不同 skillId 是两条独立状态（G44 重绑后 order 会漂，键不跟 order）
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 3, "W01", 100f));
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_B", 3, "W01", 100f));
            Assert.Equal(2, SkillToggleRuntime.CountForOwner(1));
            Assert.True(SkillToggleRuntime.Exit(1, "CUST_A"));
            Assert.True(SkillToggleRuntime.IsActive(1, "CUST_B"));

            // 同 skillId 不同玩家也是两条
            Assert.True(SkillToggleRuntime.Enter(2, "CUST_B", 3, "W01", 100f));
            Assert.Equal(2, SkillToggleRuntime.Count);
        }

        [Fact]
        public void Enter_RejectsEmptyIdAndDirtyClock()
        {
            Assert.False(SkillToggleRuntime.Enter(1, "", 1, "W01", 0f));
            Assert.False(SkillToggleRuntime.Enter(1, null, 1, "W01", 0f));
            Assert.False(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", float.NaN));
            Assert.False(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", float.PositiveInfinity));
            Assert.Equal(0, SkillToggleRuntime.Count);
        }

        [Fact]
        public void Enter_Reentry_ResetsClock()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 200f));
            SkillToggleState st;
            Assert.True(SkillToggleRuntime.TryGet(1, "CUST_A", out st));
            Assert.Equal(200f, st.ActivatedAt);
            Assert.Equal(201f, st.NextDrainAt);
            Assert.Equal(1, SkillToggleRuntime.Count);
        }

        [Fact]
        public void Exit_IsIdempotent()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            Assert.True(SkillToggleRuntime.Exit(1, "CUST_A"));
            Assert.False(SkillToggleRuntime.Exit(1, "CUST_A"));
            Assert.False(SkillToggleRuntime.IsActive(1, "CUST_A"));
            Assert.False(SkillToggleRuntime.Exit(1, ""));
            Assert.Equal(0, SkillToggleRuntime.Count);
        }

        [Fact]
        public void ExitOwner_ClearsOnlyThatOwner()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_B", 2, "W01", 100f));
            Assert.True(SkillToggleRuntime.Enter(2, "CUST_A", 1, "W02", 100f));
            Assert.Equal(2, SkillToggleRuntime.ExitOwner(1));
            Assert.Equal(1, SkillToggleRuntime.Count);
            Assert.True(SkillToggleRuntime.IsActive(2, "CUST_A"));
            Assert.Equal(0, SkillToggleRuntime.ClearOwner(1));   // 已空 ⇒ 0（幂等）
            Assert.Equal(1, SkillToggleRuntime.ClearOwner(2));
            Assert.Equal(0, SkillToggleRuntime.Count);
        }

        [Fact]
        public void ClearAll_IsIdempotent()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            Assert.Equal(1, SkillToggleRuntime.ClearAll());
            Assert.Equal(0, SkillToggleRuntime.ClearAll());
            Assert.Equal(0, SkillToggleRuntime.Count);
        }

        // ============================================================================================
        // 二、快照 + drain 拍子
        // ============================================================================================

        [Fact]
        public void SnapshotActive_CopiesAndTouchesLastSeen()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_B", 2, "W01", 100f));
            Assert.True(SkillToggleRuntime.Enter(2, "CUST_C", 3, "W02", 100f));

            var buf = new List<SkillToggleSnapshot> { new SkillToggleSnapshot() };
            Assert.Equal(2, SkillToggleRuntime.SnapshotActive(1, buf, 150f));
            Assert.Equal(2, buf.Count);          // 先清空再填（旧内容不残留）
            var ids = new List<string>();
            for (int i = 0; i < buf.Count; i++) ids.Add(buf[i].SkillId);
            Assert.Contains("CUST_A", ids);
            Assert.Contains("CUST_B", ids);
            Assert.DoesNotContain("CUST_C", ids);

            // 快照是值拷贝：账本后续变化不影响已抓的快照
            float activatedAt = buf[0].ActivatedAt;
            Assert.True(SkillToggleRuntime.Enter(1, buf[0].SkillId, 1, "W01", 999f));
            Assert.Equal(activatedAt, buf[0].ActivatedAt);

            SkillToggleState st;
            Assert.True(SkillToggleRuntime.TryGet(1, "CUST_B", out st));
            Assert.Equal(150f, st.LastSeenAt);   // 被观察到 ⇒ LastSeen 推进
            Assert.Equal(0, SkillToggleRuntime.SnapshotActive(3, buf, 150f));
            Assert.Empty(buf);
        }

        [Fact]
        public void TryCollectDrain_OnlyWhenDue()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            float sec;
            Assert.False(SkillToggleRuntime.TryCollectDrain(1, "CUST_A", 100.5f, out sec));
            Assert.Equal(0f, sec);

            Assert.True(SkillToggleRuntime.TryCollectDrain(1, "CUST_A", 101f, out sec));
            Assert.Equal(1f, sec);
            SkillToggleState st;
            Assert.True(SkillToggleRuntime.TryGet(1, "CUST_A", out st));
            Assert.Equal(1, st.DrainTicks);
            Assert.Equal(102f, st.NextDrainAt);

            // 同一时刻再收 = 未到点
            Assert.False(SkillToggleRuntime.TryCollectDrain(1, "CUST_A", 101.2f, out sec));
            Assert.True(SkillToggleRuntime.TryCollectDrain(1, "CUST_A", 102f, out sec));
        }

        [Fact]
        public void TryCollectDrain_StallDoesNotBatchCharge()
        {
            // 冻帧 10s 后只收一拍，并把下一拍重新对齐到 now+1s（不一次性补扣 10 秒）
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            float sec;
            Assert.True(SkillToggleRuntime.TryCollectDrain(1, "CUST_A", 110f, out sec));
            Assert.Equal(1f, sec);
            SkillToggleState st;
            Assert.True(SkillToggleRuntime.TryGet(1, "CUST_A", out st));
            Assert.Equal(1, st.DrainTicks);
            Assert.Equal(111f, st.NextDrainAt);
            Assert.False(SkillToggleRuntime.TryCollectDrain(1, "CUST_A", 110.5f, out sec));
        }

        [Fact]
        public void TryCollectDrain_UnknownKeyOrDirtyClock_IsFalse()
        {
            float sec;
            Assert.False(SkillToggleRuntime.TryCollectDrain(1, "CUST_X", 100f, out sec));
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_A", 1, "W01", 100f));
            Assert.False(SkillToggleRuntime.TryCollectDrain(1, "CUST_A", float.NaN, out sec));
            Assert.Equal(0f, sec);
        }

        // ============================================================================================
        // 三、容量三闸
        // ============================================================================================

        [Fact]
        public void Capacity_PerOwnerCap_RejectsNinthWithoutEvictingActive()
        {
            for (int i = 0; i < SkillToggleRuntime.MaxStatesPerOwner; i++)
            {
                Assert.True(SkillToggleRuntime.Enter(1, "CUST_" + i, i, "W01", 100f));
            }
            Assert.Equal(SkillToggleRuntime.MaxStatesPerOwner, SkillToggleRuntime.CountForOwner(1));
            Assert.False(SkillToggleRuntime.Enter(1, "CUST_OVER", 99, "W01", 100f));
            Assert.Equal(SkillToggleRuntime.MaxStatesPerOwner, SkillToggleRuntime.CountForOwner(1)); // 不淘汰活跃
            // 别的玩家不受影响
            Assert.True(SkillToggleRuntime.Enter(2, "CUST_OTHER", 1, "W02", 100f));
        }

        [Fact]
        public void Capacity_StaleEntriesArePrunedBeforeCapCheck()
        {
            for (int i = 0; i < SkillToggleRuntime.MaxStatesPerOwner; i++)
            {
                Assert.True(SkillToggleRuntime.Enter(1, "CUST_" + i, i, "W01", 100f));
            }
            // 远超 MaxIdleSeconds 之后再来：陈旧条目先被回收，新开关能进
            float later = 100f + SkillToggleRuntime.MaxIdleSeconds + 1f;
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_FRESH", 50, "W01", later));
            Assert.True(SkillToggleRuntime.IsActive(1, "CUST_FRESH"));
            Assert.Equal(1, SkillToggleRuntime.CountForOwner(1));
        }

        [Fact]
        public void Capacity_GlobalCap_HoldsAndPrunesIdle()
        {
            // 全表上限：装满后新 owner 被拒；陈旧回收后放行
            int owners = SkillToggleRuntime.MaxEntries / SkillToggleRuntime.MaxStatesPerOwner;
            for (int o = 0; o < owners; o++)
            {
                for (int i = 0; i < SkillToggleRuntime.MaxStatesPerOwner; i++)
                {
                    Assert.True(SkillToggleRuntime.Enter(1000 + o, "CUST_" + i, i, "W01", 100f));
                }
            }
            Assert.Equal(SkillToggleRuntime.MaxEntries, SkillToggleRuntime.Count);
            Assert.False(SkillToggleRuntime.Enter(9000, "CUST_NEW", 1, "W09", 100f));
            float later = 100f + SkillToggleRuntime.MaxIdleSeconds + 1f;
            Assert.True(SkillToggleRuntime.Enter(9000, "CUST_NEW", 1, "W09", later));
        }

        [Fact]
        public void PruneOwner_OnlyDropsStaleEntriesOfThatOwner()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "CUST_OLD", 1, "W01", 0f));
            Assert.True(SkillToggleRuntime.Enter(2, "CUST_OLD2", 1, "W02", 500f));
            Assert.Equal(1, SkillToggleRuntime.PruneOwner(1, SkillToggleRuntime.MaxIdleSeconds + 1f));
            Assert.False(SkillToggleRuntime.IsActive(1, "CUST_OLD"));
            Assert.True(SkillToggleRuntime.IsActive(2, "CUST_OLD2"));
        }
    }
}
