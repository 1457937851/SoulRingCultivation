using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 持续扣魂停回（尘拍板 2026-12-27「持续扣除魂力的时候，魂力不能回复」）· Core 纯规则 + 活跃账本单测。
    ///   · 账本 `SpiritDrainRuntime`：落账 / 显式清账（尾巴 0 帧）/ 过期窗（interval + TickGraceSeconds 兜底）/
    ///     重拍续命 / 多源互不清 / 按玩家隔离 / 脏输入忽略 / 容量上限；
    ///   · 规则 `SpiritRules.AutoRegenAllowedWhileDraining` + `AutoRegenPerSecondWithDrainGate`：
    ///     持续扣魂中 = 0（完全停，连定值段一起停）；不在扣魂时与 CombatAutoRegenPerSecond 逐位一致。
    /// 静态账本（全表一份）：每条测试自用互不相同的 owner id，并在 finally 清场，避免跨测试互染。
    /// </summary>
    public sealed class SpiritDrainRuntimeTests
    {
        [Fact]
        public void Note_StartsDraining_AndExpiresAfterIntervalPlusGrace()
        {
            int owner = 920001;
            try
            {
                SpiritDrainRuntime.Note(owner, "zone:1", 100f, 1f);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 100f));
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 101f));
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 101f + SpiritDrainRuntime.TickGraceSeconds - 0.001f));
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 101f + SpiritDrainRuntime.TickGraceSeconds + 0.001f));
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void Note_DefaultInterval_IsOneSecond_AndDirtyIntervalFallsBack()
        {
            int owner = 920002;
            try
            {
                // 不传 interval ⇒ 用缺省 1 秒
                SpiritDrainRuntime.Note(owner, "zone:2", 50f);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 50f + 1f + SpiritDrainRuntime.TickGraceSeconds - 0.001f));
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 50f + 1f + SpiritDrainRuntime.TickGraceSeconds + 0.001f));
                // 负 / NaN / Inf ⇒ 同样回落缺省 1 秒（不写 0 长度窗、也不写永远过期的窗）
                SpiritDrainRuntime.ClearAll();
                SpiritDrainRuntime.Note(owner, "zone:3", 50f, -5f);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 51.05f));
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 51.2f));
                SpiritDrainRuntime.ClearAll();
                SpiritDrainRuntime.Note(owner, "zone:4", 50f, float.NaN);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 51.05f));
                SpiritDrainRuntime.ClearAll();
                SpiritDrainRuntime.Note(owner, "zone:5", 50f, float.PositiveInfinity);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 51.05f));
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 52f));   // 不得被 Infinity 窗钉成永久
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void Clear_RestoresImmediately_SameTimestamp_FrameAccurateTail()
        {
            int owner = 920003;
            try
            {
                SpiritDrainRuntime.Note(owner, "channel:1", 200f, 0.5f);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 200.1f));
                // 状态结束当帧 Clear ⇒ 同一时刻立刻不再算「持续扣魂」（尾巴 0 帧，不等过期窗）
                Assert.True(SpiritDrainRuntime.Clear(owner, "channel:1"));
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 200.1f));
                // 幂等：重复 Clear 返回 false 不抛
                Assert.False(SpiritDrainRuntime.Clear(owner, "channel:1"));
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void RepeatTicks_KeepEntryAlive_BeyondFirstWindow()
        {
            int owner = 920004;
            try
            {
                SpiritDrainRuntime.Note(owner, "zone:9", 100f, 1f);
                // 第一拍窗在 101.1 过期；在 101.0 落第二拍 ⇒ 续到 102.1
                SpiritDrainRuntime.Note(owner, "zone:9", 101f, 1f);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 102f));
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 102f + SpiritDrainRuntime.TickGraceSeconds + 0.001f));
                // 更早的过期时刻不得把旧值往回写（max 语义）
                SpiritDrainRuntime.Note(owner, "zone:9", 50f, 1f);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 102f));
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void MultipleSources_AreIndependent_OnlyAllClearedStopsDraining()
        {
            int owner = 920005;
            try
            {
                SpiritDrainRuntime.Note(owner, "zone:10", 300f, 1f);
                SpiritDrainRuntime.Note(owner, "channel:11", 300f, 0.5f);
                Assert.Equal(2, SpiritDrainRuntime.Count);
                // 域关了但引导还在扣 ⇒ 仍算持续扣魂
                SpiritDrainRuntime.Clear(owner, "zone:10");
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 300.1f));
                // 引导也断了 ⇒ 立刻恢复
                SpiritDrainRuntime.Clear(owner, "channel:11");
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 300.1f));
                Assert.Equal(0, SpiritDrainRuntime.Count);
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void Owners_AreIsolated_ClearOwnerOnlyTouchesThatOwner()
        {
            int a = 920006, b = 920007;
            try
            {
                SpiritDrainRuntime.Note(a, "zone:20", 400f, 1f);
                Assert.False(SpiritDrainRuntime.IsDraining(b, 400.5f));
                SpiritDrainRuntime.Note(b, "zone:21", 400f, 1f);
                Assert.True(SpiritDrainRuntime.IsDraining(a, 400.5f));
                Assert.True(SpiritDrainRuntime.IsDraining(b, 400.5f));
                Assert.Equal(1, SpiritDrainRuntime.ClearOwner(a));
                Assert.False(SpiritDrainRuntime.IsDraining(a, 400.5f));
                Assert.True(SpiritDrainRuntime.IsDraining(b, 400.5f));
                // 不存在的 owner 清 0 条
                Assert.Equal(0, SpiritDrainRuntime.ClearOwner(920099));
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void BadInputs_AreIgnored_WithoutCreatingEntries()
        {
            int owner = 920008;
            try
            {
                SpiritDrainRuntime.ClearAll();
                SpiritDrainRuntime.Note(owner, null, 10f, 1f);
                SpiritDrainRuntime.Note(owner, "", 10f, 1f);
                SpiritDrainRuntime.Note(owner, "zone:x", float.NaN, 1f);
                SpiritDrainRuntime.Note(owner, "zone:y", float.PositiveInfinity, 1f);
                Assert.Equal(0, SpiritDrainRuntime.Count);
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 10f));
                // 空表 IsDraining / PruneExpired 安全返回
                Assert.Equal(0, SpiritDrainRuntime.PruneExpired(10f));
                Assert.False(SpiritDrainRuntime.Clear(owner, ""));
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void PruneExpired_RemovesOnlyExpiredEntries()
        {
            int owner = 920009;
            try
            {
                SpiritDrainRuntime.Note(owner, "zone:old", 10f, 1f);     // 过期于 11.1
                SpiritDrainRuntime.Note(owner, "zone:new", 50f, 1f);     // 过期于 51.1
                Assert.Equal(1, SpiritDrainRuntime.PruneExpired(20f));
                Assert.Equal(1, SpiritDrainRuntime.Count);
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 20f));
                // 过期条目不再续命
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 50.5f));
                Assert.False(SpiritDrainRuntime.IsDraining(owner, 52f));
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void Note_RespectsHardCapacityCap_AfterPruningExpired()
        {
            int owner = 920010;
            try
            {
                SpiritDrainRuntime.ClearAll();
                for (int i = 0; i < SpiritDrainRuntime.MaxEntries + 50; i++)
                {
                    SpiritDrainRuntime.Note(owner, "src:" + i, 100f, 1f);
                }
                Assert.True(SpiritDrainRuntime.Count <= SpiritDrainRuntime.MaxEntries);
                Assert.Equal(SpiritDrainRuntime.MaxEntries, SpiritDrainRuntime.Count);
                // 超帽时旧条目若已过期，先清过期腾位（新条目仍能入账）
                SpiritDrainRuntime.ClearAll();
                for (int i = 0; i < SpiritDrainRuntime.MaxEntries; i++)
                    SpiritDrainRuntime.Note(owner, "src:" + i, 100f, 1f);
                Assert.Equal(SpiritDrainRuntime.MaxEntries, SpiritDrainRuntime.Count);
                SpiritDrainRuntime.Note(owner, "src:later", 500f, 1f);   // 旧条目全过期 ⇒ prune 后能落账
                Assert.True(SpiritDrainRuntime.IsDraining(owner, 500.5f));
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }

        [Fact]
        public void WindowConstants_ArePinned()
        {
            // 兜底窗宽限 100ms、缺省拍子 1 秒（= 开关/领域/钩子 drain 拍）、全表上限 256
            Assert.Equal(0.1f, SpiritDrainRuntime.TickGraceSeconds, 6);
            Assert.Equal(1f, SpiritDrainRuntime.DefaultTickIntervalSeconds, 6);
            Assert.Equal(256, SpiritDrainRuntime.MaxEntries);
        }

        // ---------- 停回纯规则（SpiritRules 单源） ----------

        [Fact]
        public void AutoRegenAllowedWhileDraining_IsPureNegation()
        {
            Assert.False(SpiritRules.AutoRegenAllowedWhileDraining(true));
            Assert.True(SpiritRules.AutoRegenAllowedWhileDraining(false));
        }

        [Fact]
        public void AutoRegenWithDrainGate_IsZeroWhileDraining_EvenInCombat_EvenWithFlat()
        {
            // 持续扣魂中 = 完全停：无论战斗/脱战、无论有没有定值段（flat），每秒加魂都是 0
            Assert.Equal(0f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 0f, false, true), 6);
            Assert.Equal(0f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 0f, true, true), 6);
            Assert.Equal(0f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 11.414f, false, true), 6);
            Assert.Equal(0f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 11.414f, true, true), 6);
            Assert.Equal(0f, SpiritRules.AutoRegenPerSecondWithDrainGate(0f, 0f, false, true), 6);
        }

        [Fact]
        public void AutoRegenWithDrainGate_WithoutDrain_EqualsCombatAutoRegen()
        {
            // 不在持续扣魂 ⇒ 旧口径逐位不变：战斗只折基础 + flat 全给；脱战满速 + flat；负值钳 0
            Assert.Equal(
                SpiritRules.CombatAutoRegenPerSecond(3.015f, 11.414f, true),
                SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 11.414f, true, false), 6);
            Assert.Equal(
                SpiritRules.CombatAutoRegenPerSecond(3.015f, 11.414f, false),
                SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 11.414f, false, false), 6);
            Assert.Equal(12.9215f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 11.414f, true, false), 4);
            Assert.Equal(14.429f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 11.414f, false, false), 4);
            Assert.Equal(0f, SpiritRules.AutoRegenPerSecondWithDrainGate(1f, -5f, false, false), 6);
        }

        [Fact]
        public void AutoRegenWithDrainGate_TurnsBackOnImmediately_AfterDrainCleared()
        {
            // 端到端模拟：账本落账 ⇒ 停回；Clear ⇒ 同帧恢复（对应宿主回魂点的 IsDraining 查询）
            int owner = 920011;
            try
            {
                float now = 1000f;
                SpiritDrainRuntime.Note(owner, "zone:30", now, 1f);
                bool draining = SpiritDrainRuntime.IsDraining(owner, now);
                Assert.Equal(0f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 0f, false, draining), 6);
                SpiritDrainRuntime.Clear(owner, "zone:30");
                draining = SpiritDrainRuntime.IsDraining(owner, now);
                Assert.Equal(3.015f, SpiritRules.AutoRegenPerSecondWithDrainGate(3.015f, 0f, false, draining), 4);
            }
            finally { SpiritDrainRuntime.ClearAll(); }
        }
    }
}
