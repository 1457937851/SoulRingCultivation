using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 4c-3 ①：**域活性账本**（<see cref="SkillZoneActivityRuntime"/>）+ 双源门面
    /// （<see cref="SkillToggleRuntime"/> IsActive/Count/SnapshotActive）+ `toggle_origin` 运行期读侧。
    ///
    /// 锁面（四审 A-new-1 乙案 / 六审 B-3 / 八审 C-a）：
    ///   · 条目契约（Order / ActivatedAt / SoulId / Source / Token 五件套）；
    ///   · 独立容量帽（**不得**复用 MaxStatesPerOwner=8，18 条无限域并存是数据事实）；
    ///   · 同技多域 Enter/Exit 配对（Token 校验）；
    ///   · 小 ticker 只扣 Source=Hook（Zone 条目由域侧自扣，禁双扣）；
    ///   · 双源门面：9 个被动消费点零改动的基础（IsActive/Count/SnapshotActive 三面都要合并），
    ///     两个执法点专用 API（CountTogglesOnly / SnapshotActiveTogglesOnly）必须排除域条目。
    ///
    /// 静态面：账本是进程级静态表 ⇒ 归 "StaticRuntimeState" 串行域，每个用例后双向清场。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillZoneActivityLedgerTests : IDisposable
    {
        public void Dispose()
        {
            SkillZoneActivityRuntime.ClearAll();
            SkillToggleRuntime.ClearAll();
            SkillToggleRuntime.ClearExitRecords();
        }

        // ============================================================================================
        // 一、条目契约（六审 B-3）
        // ============================================================================================

        [Fact]
        public void Enter_RecordsFullContract()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(
                1, "CUST_Z", order: 4, soulId: "W16", now: 100f,
                source: SkillZoneActivitySource.Hook,
                token: 777,
                maxDuration: 30f,
                drainSpiritPct: 2.5f, drainHpPct: 0f, drainStaminaPct: 1f));

            SkillZoneActivityState st;
            Assert.True(SkillZoneActivityRuntime.TryGet(1, "CUST_Z", out st));
            Assert.Equal("CUST_Z", st.SkillId);
            Assert.Equal(4, st.Order);                       // B-3：Order 必带（StateBit 去重靠它）
            Assert.Equal("W16", st.SoulId);                  // 缺口①乙案：SoulId 安全网数据源
            Assert.Equal(SkillZoneActivitySource.Hook, st.Source);
            Assert.Equal(777, st.Token);
            Assert.Equal(100f, st.ActivatedAt);
            Assert.Equal(30f, st.MaxDuration);
            Assert.Equal(2.5f, st.DrainSpiritPct);
            Assert.Equal(0f, st.DrainHpPct);
            Assert.Equal(1f, st.DrainStaminaPct);
            Assert.Equal(101f, st.NextDrainAt);              // 首拍 = 进入 + 1s
            Assert.Equal(0, st.DrainTicks);
        }

        [Fact]
        public void Enter_RefreshesOnReentry()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 2, "W16", 100f, SkillZoneActivitySource.Hook, 0, 30f));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 5, "W16v2", 200f, SkillZoneActivitySource.Hook, 0, 10f));
            SkillZoneActivityState st;
            Assert.True(SkillZoneActivityRuntime.TryGet(1, "CUST_Z", out st));
            Assert.Equal(5, st.Order);
            Assert.Equal("W16v2", st.SoulId);
            Assert.Equal(200f, st.ActivatedAt);
            Assert.Equal(10f, st.MaxDuration);
            Assert.Equal(1, SkillZoneActivityRuntime.Count);
        }

        [Fact]
        public void Enter_RejectsBadInput()
        {
            Assert.False(SkillZoneActivityRuntime.Enter(1, "", 1, "W16", 100f, SkillZoneActivitySource.Hook));
            Assert.False(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 1, "W16", 100f, SkillZoneActivitySource.None));
            Assert.False(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 1, "W16", float.NaN, SkillZoneActivitySource.Zone));
            Assert.Equal(0, SkillZoneActivityRuntime.Count);
        }

        [Fact]
        public void Enter_SanitizesDrainPct()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 1, "W16", 100f, SkillZoneActivitySource.Hook,
                0, 0f, drainSpiritPct: -3f, drainHpPct: float.NaN, drainStaminaPct: 2f));
            SkillZoneActivityState st;
            Assert.True(SkillZoneActivityRuntime.TryGet(1, "CUST_Z", out st));
            Assert.Equal(0f, st.DrainSpiritPct);
            Assert.Equal(0f, st.DrainHpPct);
            Assert.Equal(2f, st.DrainStaminaPct);
        }

        [Fact]
        public void Enter_SanitizesMaxDuration()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 1, "W16", 100f, SkillZoneActivitySource.Hook,
                0, maxDuration: -5f));
            SkillZoneActivityState st;
            Assert.True(SkillZoneActivityRuntime.TryGet(1, "CUST_Z", out st));
            Assert.Equal(0f, st.MaxDuration);   // 脏/负值 ⇒ 0 = 不限（同 toggle 账本的消毒方向）
        }

        // ============================================================================================
        // 二、同技多域 Enter/Exit 配对（Token 校验）
        // ============================================================================================

        [Fact]
        public void Exit_TokenMismatchKeepsEntry()
        {
            // 同技多域：先来的域 A 被 RecallOwnedBy 拆掉时，后来者 B 已把条目顶掉
            Assert.True(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 1, "W16", 100f, SkillZoneActivitySource.Zone, token: 111));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 1, "W16", 101f, SkillZoneActivitySource.Zone, token: 222));

            Assert.False(SkillZoneActivityRuntime.Exit(1, "CUST_Z", 111));   // 旧实体不得清掉新实体的条目
            Assert.True(SkillZoneActivityRuntime.IsActive(1, "CUST_Z"));

            Assert.True(SkillZoneActivityRuntime.Exit(1, "CUST_Z", 222));
            Assert.False(SkillZoneActivityRuntime.IsActive(1, "CUST_Z"));
        }

        [Fact]
        public void Exit_TokenZeroForcesRemoval()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "CUST_Z", 1, "W16", 100f, SkillZoneActivitySource.Zone, 999));
            Assert.True(SkillZoneActivityRuntime.Exit(1, "CUST_Z"));          // 0 = 不校验（换魂/退世界/执法清）
            Assert.False(SkillZoneActivityRuntime.Exit(1, "CUST_Z"));         // 幂等
        }

        [Fact]
        public void ExitOwner_RemovesOnlyThatOwner()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "A", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "B", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.True(SkillZoneActivityRuntime.Enter(2, "A", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.Equal(2, SkillZoneActivityRuntime.ExitOwner(1));
            Assert.Equal(1, SkillZoneActivityRuntime.Count);
            Assert.True(SkillZoneActivityRuntime.IsActive(2, "A"));
            Assert.Equal(0, SkillZoneActivityRuntime.ExitOwner(1));
        }

        [Fact]
        public void ClearAll_IsIdempotent()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "A", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.Equal(1, SkillZoneActivityRuntime.ClearAll());
            Assert.Equal(0, SkillZoneActivityRuntime.ClearAll());
            Assert.Equal(0, SkillZoneActivityRuntime.Count);
        }

        // ============================================================================================
        // 三、独立容量帽（MaxStatesPerOwner=8 不适用）
        // ============================================================================================

        [Fact]
        public void Capacity_IsIndependentOfToggleLedgerCap()
        {
            Assert.True(SkillZoneActivityRuntime.MaxEntriesPerOwner > SkillToggleRuntime.MaxStatesPerOwner);
            // 18 条 duration=0 无限域并存是数据事实（v4 迁移行），必须全部进得来
            for (int i = 0; i < 18; i++)
            {
                Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE_" + i.ToString(), i, "W16", 100f, SkillZoneActivitySource.Zone, i));
            }
            Assert.Equal(18, SkillZoneActivityRuntime.CountForOwner(1));
        }

        [Fact]
        public void Capacity_RejectsBeyondPerOwnerCap()
        {
            for (int i = 0; i < SkillZoneActivityRuntime.MaxEntriesPerOwner; i++)
            {
                Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE_" + i.ToString(), i, "W16", 100f, SkillZoneActivitySource.Zone, i + 1));
            }
            Assert.False(SkillZoneActivityRuntime.Enter(1, "ZONE_OVER", 1, "W16", 100f, SkillZoneActivitySource.Zone, 9999));
            Assert.Equal(SkillZoneActivityRuntime.MaxEntriesPerOwner, SkillZoneActivityRuntime.CountForOwner(1));
        }

        [Fact]
        public void CountHooksForOwner_ExcludesZoneEntries()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "A", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "B", 1, "W16", 100f, SkillZoneActivitySource.Hook));
            Assert.Equal(2, SkillZoneActivityRuntime.CountForOwner(1));
            Assert.Equal(1, SkillZoneActivityRuntime.CountHooksForOwner(1));
        }

        // ============================================================================================
        // 四、小 ticker 的扣租与到期（B-new-5：只扣 Hook 源）
        // ============================================================================================

        [Fact]
        public void HookDrain_TickAdvancesAndAccumulates()
        {
            Assert.True(SkillZoneActivityRuntime.Enter(1, "HOOK", 1, "W16", 100f, SkillZoneActivitySource.Hook,
                0, 30f, 2f, 0f, 0f));

            float seconds;
            Assert.False(SkillZoneActivityRuntime.TryCollectHookDrain(1, "HOOK", 100.5f, out seconds)); // 未到点
            Assert.Equal(0f, seconds);

            Assert.True(SkillZoneActivityRuntime.TryCollectHookDrain(1, "HOOK", 101f, out seconds));
            Assert.Equal(SkillToggleRules.DrainTickSeconds, seconds);

            SkillZoneActivityState st;
            Assert.True(SkillZoneActivityRuntime.TryGet(1, "HOOK", out st));
            Assert.Equal(1, st.DrainTicks);
            Assert.Equal(seconds, st.DrainChargedSeconds);
            Assert.Equal(102f, st.NextDrainAt);

            // 卡帧不批量补扣：一次调用只推一拍
            Assert.True(SkillZoneActivityRuntime.TryCollectHookDrain(1, "HOOK", 200f, out seconds));
            Assert.True(SkillZoneActivityRuntime.TryGet(1, "HOOK", out st));
            Assert.Equal(2, st.DrainTicks);
            Assert.Equal(201f, st.NextDrainAt);
        }

        [Fact]
        public void HookDrain_RefusesZoneSource()
        {
            // 域条目的 drain 由 DdPersistentZone 自己扣（B8）⇒ 小 ticker 扣不到（防双扣）
            Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE", 1, "W16", 100f, SkillZoneActivitySource.Zone,
                42, 0f, 5f, 5f, 5f));
            float seconds;
            Assert.False(SkillZoneActivityRuntime.TryCollectHookDrain(1, "ZONE", 500f, out seconds));
            SkillZoneActivityState st;
            Assert.True(SkillZoneActivityRuntime.TryGet(1, "ZONE", out st));
            Assert.Equal(0, st.DrainTicks);
        }

        [Fact]
        public void HasHookDrain_OnlyWhenAnyPctDeclared()
        {
            var none = new SkillZoneActivitySnapshot();
            Assert.False(SkillZoneActivityRuntime.HasHookDrain(none));

            var some = new SkillZoneActivitySnapshot { DrainHpPct = 1f };
            Assert.True(SkillZoneActivityRuntime.HasHookDrain(some));
        }

        [Fact]
        public void IsExpired_ZeroMaxDurationMeansInfinite()
        {
            var infinite = new SkillZoneActivitySnapshot { ActivatedAt = 0f, MaxDuration = 0f };
            Assert.False(SkillZoneActivityRuntime.IsExpired(infinite, 999999f));

            var bounded = new SkillZoneActivitySnapshot { ActivatedAt = 100f, MaxDuration = 30f };
            Assert.False(SkillZoneActivityRuntime.IsExpired(bounded, 129.9f));
            Assert.True(SkillZoneActivityRuntime.IsExpired(bounded, 130f));
        }

        [Fact]
        public void NoteAllActiveExits_LandsInToggleLastExitTable()
        {
            // 探针 dd_togglestate 的 lastExit 数据源：域条目的退出原因也要落进同一张表
            Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.Equal(1, SkillZoneActivityRuntime.NoteAllActiveExits(SkillToggleExitReason.WorldExit, 200f));

            var exits = new List<SkillToggleExitRecord>();
            Assert.Equal(1, SkillToggleRuntime.CopyLastExits(1, exits));
            Assert.Equal("ZONE", exits[0].SkillId);
            Assert.Equal(SkillToggleExitReason.WorldExit, exits[0].Reason);
            // 只记账不摘条目（调用方随后照旧 ClearAll）
            Assert.True(SkillZoneActivityRuntime.IsActive(1, "ZONE"));
        }

        // ============================================================================================
        // 五、双源门面（四审 A-new-4 R2：IsActive/Count/SnapshotActive 三面都合并）
        // ============================================================================================

        [Fact]
        public void Facade_IsActiveIncludesZoneLedger()
        {
            Assert.False(SkillToggleRuntime.IsActive(1, "ZONE"));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE", 1, "W16", 100f, SkillZoneActivitySource.Zone, 5));
            Assert.True(SkillToggleRuntime.IsActive(1, "ZONE"));     // 域源
            Assert.True(SkillToggleRuntime.Enter(1, "TOGGLE", 2, "W16", 100f));
            Assert.True(SkillToggleRuntime.IsActive(1, "TOGGLE"));   // toggle 源
            Assert.False(SkillToggleRuntime.IsActive(1, "MISSING"));
            Assert.False(SkillToggleRuntime.IsActive(1, ""));
        }

        [Fact]
        public void Facade_CountMergesButTogglesOnlyDoesNot()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "TOGGLE", 1, "W16", 100f));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.Equal(2, SkillToggleRuntime.Count);
            Assert.Equal(1, SkillToggleRuntime.CountTogglesOnly);
        }

        [Fact]
        public void Facade_SnapshotMergesAndCarriesOrder()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "TOGGLE", 3, "W16", 100f));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE", 7, "W16", 100f, SkillZoneActivitySource.Zone, 5));

            var buf = new List<SkillToggleSnapshot>();
            Assert.Equal(2, SkillToggleRuntime.SnapshotActive(1, buf, 101f));

            int toggleOrder = -1;
            int zoneOrder = -1;
            for (int i = 0; i < buf.Count; i++)
            {
                if (buf[i].SkillId == "TOGGLE") toggleOrder = buf[i].Order;
                if (buf[i].SkillId == "ZONE") zoneOrder = buf[i].Order;
            }
            // 域条目 Order 必带（缺省 0 会让 StateBit:227 把多域去重成一条 order=0 状态位）
            Assert.Equal(3, toggleOrder);
            Assert.Equal(7, zoneOrder);
        }

        [Fact]
        public void Facade_SnapshotTogglesOnlyExcludesZoneEntries()
        {
            Assert.True(SkillToggleRuntime.Enter(1, "TOGGLE", 1, "W16", 100f));
            Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE", 1, "W16", 100f, SkillZoneActivitySource.Zone));

            var buf = new List<SkillToggleSnapshot>();
            Assert.Equal(1, SkillToggleRuntime.SnapshotActiveTogglesOnly(1, buf, 101f));
            Assert.Equal("TOGGLE", buf[0].SkillId);
        }

        [Fact]
        public void Facade_ToggleExitDoesNotTouchZoneEntry()
        {
            // 两个执法点（TickToggles/ForceExitToggles）只清真 toggle ⇒ 域条目必须扛得住 ExitOwner/ClearAll 之外的写入
            Assert.True(SkillZoneActivityRuntime.Enter(1, "ZONE", 1, "W16", 100f, SkillZoneActivitySource.Zone));
            Assert.Equal(0, SkillToggleRuntime.ExitOwner(1));      // 真 toggle 表里没有 ⇒ 移除 0 条
            Assert.True(SkillToggleRuntime.IsActive(1, "ZONE"));
        }

        // ============================================================================================
        // 六、`toggle_origin` 运行期读侧（A-new-2 方案 a）
        // ============================================================================================

        [Fact]
        public void ReadsFlagToken_OnlyLiteralOne()
        {
            Assert.True(SkillParamRules.ReadsFlagToken("duration=0;toggle_origin=1", SkillParamRules.ToggleOriginParamKey));
            Assert.False(SkillParamRules.ReadsFlagToken("duration=0;toggle_origin=0", SkillParamRules.ToggleOriginParamKey));
            Assert.False(SkillParamRules.ReadsFlagToken("duration=0;toggle_origin=true", SkillParamRules.ToggleOriginParamKey));
            Assert.False(SkillParamRules.ReadsFlagToken("duration=0", SkillParamRules.ToggleOriginParamKey));
            Assert.False(SkillParamRules.ReadsFlagToken("", SkillParamRules.ToggleOriginParamKey));
            // 容忍落种写入的空值键（prefab= 之类）
            Assert.True(SkillParamRules.ReadsFlagToken("prefab=;duration=0;toggle_origin=1;", SkillParamRules.ToggleOriginParamKey));
        }

        [Fact]
        public void DeliveryPlan_CarriesToggleOriginFromRawParams()
        {
            DeliveryPlan plain = ZoneDelivery("duration=0;drain_spirit_pct=0.5");
            Assert.False(plain.ToggleOrigin);

            DeliveryPlan marked = ZoneDelivery("duration=0;drain_spirit_pct=0.5;toggle_origin=1");
            Assert.True(marked.ToggleOrigin);
        }

        [Fact]
        public void ZonePlanCompilesAndCarriesToggleOrigin()
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.Self, "", SkillDelivery.PersistentZone,
                    "duration=0;tick_interval=1;toggle_origin=1", "damage:scale=1,type=slash"),
                out plan, out error), error);
            Assert.NotNull(plan);
            Assert.True(plan.Delivery.ToggleOrigin);
            Assert.Equal(0f, plan.Delivery.Duration);
        }

        private static DeliveryPlan ZoneDelivery(string rawParams)
        {
            return new DeliveryPlan(
                SkillDelivery.PersistentZone, 0, 0f, 0f, 0f, 0f, 3f, 0f, 0, 0f, false,
                false, 1f, 0f, false, rawParams);
        }

        private static ActiveSkillRowV2 Row(
            SkillTargeting targeting,
            string targetParams,
            SkillDelivery delivery,
            string deliveryParams,
            string payloads)
        {
            SkillParamMap tp;
            SkillParamMap dp;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap(targetParams, out tp, out error), error);
            Assert.True(SkillParamSyntax.TryParseParamMap(deliveryParams, out dp, out error), error);
            List<SkillPayloadSpec> parsedPayloads;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloads, out parsedPayloads, out error), error);

            return new ActiveSkillRowV2
            {
                SkillId = "TEST_4C3",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "测试技能",
                School = "强攻",
                Targeting = targeting,
                TargetParams = tp,
                Delivery = delivery,
                DeliveryParams = dp,
                Payloads = parsedPayloads
            };
        }
    }
}
