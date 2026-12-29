using System;
using System.Collections.Generic;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G45 开关技 · G27-C1 片：纯规则层（钳制 / 三闸 / 退 CD / 持续消耗拍子 / tick 裁决）。
    ///
    /// 口径来源（设计 §2.1/§2.2/§2.5 实读）：
    ///   · 退 CD = <c>剩余 × off_cd_ratio</c>，写回经宿主 <c>SetCooldownAfterCdr</c>（成品秒数，**不再乘 CDR**）；
    ///   · 只有**手动关闭**会退 CD：到期/资源尽/死亡/换魂/定义消失一律 0；
    ///   · 刷 CD 三闸：0.4s 守卫（整发忽略）→ 1.0s MinOnSeconds（可关但不退）→ ratio 硬钳 [0,1]；
    ///   · drain 拍子 = 1s 一拍；hp 维必须留 <see cref="SkillCostRules.MinHpRemain"/>。
    ///
    /// 静态面：本类碰 <see cref="SkillTogglePayloadRegistry"/>（全局旁表）⇒ 归 "StaticRuntimeState" 串行域。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillToggleRulesTests : IDisposable
    {
        public void Dispose()
        {
            SkillTogglePayloadRegistry.Clear();
        }

        private static SkillDefV3 ToggleDef(string id, Action<SkillDefToggleV3> tweak = null)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = id, WuhunId = "W01", Name = "开关" };
            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            if (tweak != null) tweak(def.Toggle);
            return def;
        }

        // ============================================================================================
        // 一、ToConfig：唯一构造口 + 脏值回落方向（中性，不发明语义）
        // ============================================================================================

        [Fact]
        public void ToConfig_Null_IsNull()
        {
            Assert.Null(SkillToggleRules.ToConfig(null));
        }

        [Fact]
        public void ToConfig_DefaultContainer_IsNeutral()
        {
            var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3());
            Assert.NotNull(spec);
            Assert.False(spec.Enabled);
            Assert.False(spec.Openable);          // enabled=false ⇒ 宿主零 Enter/ticker（旧行为支点）
            Assert.Equal(0f, spec.DrainPerSec);
            Assert.Equal(SkillResourceKind.Spirit, spec.DrainResource);
            Assert.Equal(0f, spec.MaxDuration);
            Assert.Equal(0f, spec.OffCdRatio);
            Assert.False(spec.HasDrain);
            Assert.False(spec.HasMaxDuration);
            Assert.False(spec.DrainDirty);
            Assert.False(spec.MaxDurationDirty);
            Assert.False(spec.OffCdRatioDirty);
        }

        [Fact]
        public void ToConfig_EnabledContainer_IsOpenable()
        {
            var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, DrainPerSec = 3f, OffCdRatio = 0.5f });
            Assert.True(spec.Enabled);
            Assert.True(spec.Openable);
            Assert.True(spec.HasDrain);
            Assert.Equal(3f, spec.DrainPerSec);
            Assert.Equal(0.5f, spec.OffCdRatio);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity)]
        [InlineData(-2f)]
        public void ToConfig_DirtyDrain_FallsBackToZero_AndFlags(float raw)
        {
            var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, DrainPerSec = raw });
            Assert.Equal(0f, spec.DrainPerSec);   // 不扣（方向：宁可少扣，不静默暴扣）
            Assert.True(spec.DrainDirty);         // 但**留痕**（宿主可一次性告警，不静默）
            Assert.False(spec.HasDrain);
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(-5f)]
        [InlineData(float.PositiveInfinity)]
        public void ToConfig_DirtyDuration_FallsBackToZero(float raw)
        {
            var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, MaxDuration = raw });
            Assert.Equal(0f, spec.MaxDuration);    // 0 = 不限（与字段缺省同义，不发明「立刻到期」）
            Assert.True(spec.MaxDurationDirty);
            Assert.False(spec.HasMaxDuration);
        }

        [Theory]
        [InlineData(2.5f, 1f)]
        [InlineData(-1f, 0f)]
        [InlineData(float.NaN, 0f)]
        [InlineData(0.25f, 0.25f)]
        public void ToConfig_DirtyRatio_ClampedIntoUnit(float raw, float expected)
        {
            var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, OffCdRatio = raw });
            Assert.Equal(expected, spec.OffCdRatio);
            Assert.True(spec.OffCdRatioDirty || raw == expected);
        }

        [Fact]
        public void ToConfig_UnknownResourceEnum_DoesNotFoldToHp()
        {
            var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, DrainResource = (SkillResourceKind)99 });
            Assert.Equal(SkillResourceKind.Spirit, spec.DrainResource);
        }

        // ============================================================================================
        // 二、三闸：0.4s 守卫 / 1.0s MinOnSeconds / ratio 硬钳
        // ============================================================================================

        [Fact]
        public void GuardConstants_AreTheDesignNumbers()
        {
            Assert.Equal(0.4f, SkillToggleRules.SwitchGuardSeconds);
            Assert.Equal(1.0f, SkillToggleRules.MinOnSeconds);
            Assert.Equal(1.0f, SkillToggleRules.DrainTickSeconds);
            Assert.Equal(1f, SkillToggleRules.OffCdRatioMax);
            // 守卫必须短于退 CD 闸，否则「可关」与「能退」永远同刻，两闸失去区分意义
            Assert.True(SkillToggleRules.SwitchGuardSeconds < SkillToggleRules.MinOnSeconds);
        }

        [Theory]
        [InlineData(0f, true)]
        [InlineData(0.39f, true)]
        [InlineData(0.4f, false)]
        [InlineData(0.6f, false)]
        public void InSwitchGuard_IgnoresPressBeforeGuard(float onSeconds, bool expected)
        {
            Assert.Equal(expected, SkillToggleRules.InSwitchGuard(onSeconds));
            Assert.Equal(!expected, SkillToggleRules.ShouldAllowOff(onSeconds));
        }

        [Theory]
        [InlineData(float.NaN)]
        [InlineData(float.PositiveInfinity)]
        public void InSwitchGuard_DirtyDuration_FailsSafeToIgnore(float onSeconds)
        {
            // 脏时长 ⇒ 视为还在守卫内（宁可这次按不生效，也不放行一次未知时长的关闭）
            Assert.True(SkillToggleRules.InSwitchGuard(onSeconds));
            Assert.False(SkillToggleRules.ShouldAllowOff(onSeconds));
            Assert.Equal(0f, SkillToggleRules.RefundSeconds(10f, 1f, onSeconds));
        }

        [Fact]
        public void ShouldAllowOff_AfterGuardButBeforeMinOn_ClosesWithoutRefund()
        {
            // 0.4s ≤ on < 1.0s：**可以关**（开关不该被卡住），但一分 CD 都不退（刷 CD 核心护栏）
            Assert.True(SkillToggleRules.ShouldAllowOff(0.5f));
            Assert.Equal(0f, SkillToggleRules.RefundSeconds(10f, 1f, 0.5f));
            Assert.Equal(10f, SkillToggleRules.RemainingAfterOff(10f, 0f));
        }

        // ============================================================================================
        // 三、退 CD 公式（设计 §2.2 实读：refund = 剩余 × ratio；写回 = 剩余 − refund）
        // ============================================================================================

        [Theory]
        [InlineData(10f, 0f, 0f)]
        [InlineData(10f, 0.25f, 2.5f)]
        [InlineData(10f, 1f, 10f)]
        [InlineData(0f, 1f, 0f)]
        [InlineData(-3f, 1f, 0f)]
        [InlineData(float.NaN, 1f, 0f)]
        public void RefundSeconds_Table(float remaining, float ratio, float expected)
        {
            Assert.Equal(expected, SkillToggleRules.RefundSeconds(remaining, ratio, 5f));
        }

        [Fact]
        public void RefundSeconds_BeforeMinOn_IsZero_EvenAtFullRatio()
        {
            Assert.Equal(0f, SkillToggleRules.RefundSeconds(10f, 1f, SkillToggleRules.MinOnSeconds - 0.01f));
            Assert.Equal(5f, SkillToggleRules.RefundSeconds(10f, 0.5f, SkillToggleRules.MinOnSeconds));
        }

        [Fact]
        public void RefundSeconds_NeverExceedsRemaining()
        {
            // 脏 ratio（钳到 1）也只能退光，不能退成负 CD
            Assert.Equal(7f, SkillToggleRules.RefundSeconds(7f, 9f, 5f));
        }

        [Theory]
        [InlineData(10f, 2.5f, 7.5f)]   // ratio 0.25
        [InlineData(10f, 10f, 0f)]      // ratio 1 ⇒ 立即可再放
        [InlineData(10f, 0f, 10f)]      // ratio 0 ⇒ 原样不动
        [InlineData(0f, 0f, 0f)]
        [InlineData(float.NaN, 0f, 0f)]
        public void RemainingAfterOff_Table(float remaining, float refund, float expected)
        {
            Assert.Equal(expected, SkillToggleRules.RemainingAfterOff(remaining, refund));
        }

        [Fact]
        public void RefundPipeline_MatchesSetCooldownAfterCdrContract()
        {
            // 宿主接线口径：remaining（已含 CDR 的成品秒数）→ refund → SetCooldownAfterCdr(remaining − refund)
            const float remaining = 12f;
            float refund = SkillToggleRules.RefundSeconds(remaining, 0.5f, 3f);
            Assert.Equal(6f, refund);
            Assert.Equal(6f, SkillToggleRules.RemainingAfterOff(remaining, refund));
        }

        // ============================================================================================
        // 四、持续消耗：拍子 / 到期 / 付得起（hp 保底）
        // ============================================================================================

        [Theory]
        [InlineData(4f, 1f, 4f)]
        [InlineData(4f, 0.5f, 2f)]
        [InlineData(0f, 1f, 0f)]
        [InlineData(-1f, 1f, 0f)]
        [InlineData(4f, 0f, 0f)]
        [InlineData(float.NaN, 1f, 0f)]
        public void DrainTickCost_Table(float drainPerSec, float dt, float expected)
        {
            Assert.Equal(expected, SkillToggleRules.DrainTickCost(drainPerSec, dt));
        }

        [Theory]
        [InlineData(0f, 0f, false)]    // 0 = 不限
        [InlineData(5f, 10f, false)]   // 10 − 5 = 5 < 10 未到
        [InlineData(0f, 5f, true)]     // 10 − 0 = 10 ≥ 5 已到
        [InlineData(9.9f, 5f, false)]
        public void IsExpired_Table(float activatedAt, float maxDuration, bool expected)
        {
            Assert.Equal(expected, SkillToggleRules.IsExpired(activatedAt, maxDuration, 10f));
        }

        [Fact]
        public void IsExpired_UnlimitedOrDirty_IsNever()
        {
            Assert.False(SkillToggleRules.IsExpired(0f, 0f, 1e6f));       // 0 = 不限
            Assert.False(SkillToggleRules.IsExpired(0f, float.NaN, 5f));  // 脏 ⇒ 不限
            Assert.True(SkillToggleRules.IsExpired(0f, 5f, 5f));          // 端点：恰好到点即到期
            Assert.False(SkillToggleRules.IsExpired(0f, 5f, 4.99f));
        }

        [Fact]
        public void CanAfford_HpMustLeaveMinHpRemain()
        {
            // 扣血维绝不扣死（与施放扣血同源常量）
            Assert.False(SkillToggleRules.CanAfford(30f, 30f, SkillResourceKind.Hp));
            Assert.True(SkillToggleRules.CanAfford(29f, 30f, SkillResourceKind.Hp));
            Assert.Equal(1f, SkillCostRules.MinHpRemain);
            // 魂/体维只要够扣
            Assert.True(SkillToggleRules.CanAfford(30f, 30f, SkillResourceKind.Spirit));
            Assert.False(SkillToggleRules.CanAfford(30f, 29.9f, SkillResourceKind.Stamina));
            // 零消耗恒付得起；脏可用量 ⇒ 付不起（保守）
            Assert.True(SkillToggleRules.CanAfford(0f, 0f, SkillResourceKind.Hp));
            Assert.False(SkillToggleRules.CanAfford(1f, float.NaN, SkillResourceKind.Spirit));
        }

        // ============================================================================================
        // 五、tick 裁决（宿主每帧调；优先级：到期 > 耗尽 > 收租）
        // ============================================================================================

        private static SkillToggleSpec Spec(float drain = 0f, float maxDuration = 0f, SkillResourceKind res = SkillResourceKind.Spirit, bool enabled = true)
        {
            return SkillToggleRules.ToConfig(new SkillDefToggleV3
            {
                Enabled = enabled,
                DrainPerSec = drain,
                MaxDuration = maxDuration,
                DrainResource = res,
            });
        }

        [Fact]
        public void ResolveTick_Disabled_IsDefinitionGone()
        {
            float sec;
            Assert.Equal(SkillToggleExitReason.DefinitionGone,
                SkillToggleRules.ResolveTick(Spec(enabled: false), 0f, 0f, 1f, 100f, out sec));
            Assert.Equal(0f, sec);
        }

        [Fact]
        public void ResolveTick_IdleBeforeFirstTick_IsNone()
        {
            float sec;
            var spec = Spec(drain: 2f);
            Assert.Equal(SkillToggleExitReason.None, SkillToggleRules.ResolveTick(spec, 100f, 101f, 100.5f, 50f, out sec));
            Assert.Equal(0f, sec);
        }

        [Fact]
        public void ResolveTick_DrainDue_ChargesOneSecond()
        {
            float sec;
            var spec = Spec(drain: 2f);
            Assert.Equal(SkillToggleExitReason.None, SkillToggleRules.ResolveTick(spec, 100f, 101f, 101f, 50f, out sec));
            Assert.Equal(1f, sec);
            Assert.Equal(2f, SkillToggleRules.DrainTickCost(spec.DrainPerSec, sec));
        }

        [Fact]
        public void ResolveTick_ExpiredWins_AndDoesNotCharge()
        {
            float sec;
            var spec = Spec(drain: 2f, maxDuration: 5f);
            // 到点既是拍子也是到期 ⇒ 到期优先，且不白扣这一次
            Assert.Equal(SkillToggleExitReason.Expired, SkillToggleRules.ResolveTick(spec, 100f, 101f, 105f, 50f, out sec));
            Assert.Equal(0f, sec);
        }

        [Fact]
        public void ResolveTick_PoorResource_IsExhausted_AndDoesNotCharge()
        {
            float sec;
            var spec = Spec(drain: 2f, res: SkillResourceKind.Spirit);
            Assert.Equal(SkillToggleExitReason.Exhausted, SkillToggleRules.ResolveTick(spec, 100f, 101f, 101f, 1.9f, out sec));
            Assert.Equal(0f, sec);
            // hp 维：够但会扣死 ⇒ 也算耗尽
            var hpSpec = Spec(drain: 5f, res: SkillResourceKind.Hp);
            Assert.Equal(SkillToggleExitReason.Exhausted, SkillToggleRules.ResolveTick(hpSpec, 100f, 101f, 101f, 5f, out sec));
            Assert.Equal(SkillToggleExitReason.None, SkillToggleRules.ResolveTick(hpSpec, 100f, 101f, 101f, 6f, out sec));
        }

        // ============================================================================================
        // 六、关闭载荷旁表（多载荷；与 empower 单载荷旁表同构）
        // ============================================================================================

        [Fact]
        public void Registry_RegistersOnlyEnabledToggleWithPayloads()
        {
            var defs = new List<SkillDefV3>
            {
                ToggleDef("CUST_T_ON", t => { t.OffPayloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct")); }),
                ToggleDef("CUST_T_OFF_ONLY", t => { t.Enabled = false; t.OffPayloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct")); }),
                ToggleDef("CUST_T_NOPAY"),
                new SkillDefV3 { SkillId = "CUST_PLAIN" },
            };
            var diag = new List<string>();
            int n = SkillTogglePayloadRegistry.Register(defs, diag);
            Assert.Equal(1, n);
            Assert.Equal(1, SkillTogglePayloadRegistry.Count);
            SkillPrimitivePlan plan;
            Assert.True(SkillTogglePayloadRegistry.TryGet("CUST_T_ON", out plan));
            Assert.NotNull(plan);
            Assert.Single(plan.Payloads);
            Assert.False(SkillTogglePayloadRegistry.TryGet("CUST_T_OFF_ONLY", out plan));
            Assert.False(SkillTogglePayloadRegistry.TryGet("CUST_T_NOPAY", out plan));
            Assert.Null(SkillTogglePayloadRegistry.PlanOf("CUST_PLAIN"));
            Assert.Empty(diag);
        }

        [Fact]
        public void Registry_MultiPayload_KeepsOrderAndCount()
        {
            var defs = new List<SkillDefV3>
            {
                ToggleDef("CUST_T_MULTI", t =>
                {
                    t.OffPayloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct"));
                    t.OffPayloads.Add(Payload(SkillPayloadKind.HealResource, "resource", "hp"));
                }),
            };
            Assert.Equal(1, SkillTogglePayloadRegistry.Register(defs, null));
            SkillPrimitivePlan plan = SkillTogglePayloadRegistry.PlanOf("CUST_T_MULTI");
            Assert.NotNull(plan);
            Assert.Equal(2, plan.Payloads.Count);
            Assert.Equal(SkillPayloadKind.ApplyBuff, plan.Payloads[0].Kind);
            Assert.Equal(SkillPayloadKind.HealResource, plan.Payloads[1].Kind);
        }

        [Fact]
        public void Registry_RespectsAcceptedIdFilter_AndDedupes()
        {
            var defs = new List<SkillDefV3>
            {
                ToggleDef("CUST_T_A", t => t.OffPayloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct"))),
                ToggleDef("CUST_T_B", t => t.OffPayloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct"))),
                ToggleDef("CUST_T_A", t => t.OffPayloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "armor_flat"))),
            };
            var diag = new List<string>();
            Assert.Equal(1, SkillTogglePayloadRegistry.Register(defs, diag, new List<string> { "CUST_T_A" }));
            Assert.Equal(1, SkillTogglePayloadRegistry.Count);
            Assert.Contains(diag, d => d.Contains("同批重复定义"));
            Assert.Equal(0, SkillTogglePayloadRegistry.Register(new List<SkillDefV3>(), null, new List<string> { "CUST_T_A" }));
            Assert.Equal(0, SkillTogglePayloadRegistry.Count);   // Register 每次先清（定义库重载口径）
        }

        [Fact]
        public void Registry_Clear_EmptiesTable()
        {
            var defs = new List<SkillDefV3> { ToggleDef("CUST_T_C", t => t.OffPayloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "move_speed_pct"))) };
            Assert.Equal(1, SkillTogglePayloadRegistry.Register(defs, null));
            SkillTogglePayloadRegistry.Clear();
            Assert.Equal(0, SkillTogglePayloadRegistry.Count);
            Assert.Null(SkillTogglePayloadRegistry.PlanOf("CUST_T_C"));
        }

        // ============================================================================================
        // 批 3 · S3 · P1-5：toggle.min_on 最短维持（4 例）
        // ============================================================================================

        [Fact]
        public void MinOnZero_KeepsOldBehavior()
        {
            // 缺省 0：0.4s 守卫后可关（退不退 CD 另说）；退 CD 门槛回 1.0s 常量
            Assert.True(SkillToggleRules.ShouldAllowOff(0.4f, 0f));
            Assert.False(SkillToggleRules.ShouldAllowOff(0.39f, 0f));
            Assert.False(SkillToggleRules.MeetsRefundDuration(0.99f, 0f));
            Assert.True(SkillToggleRules.MeetsRefundDuration(1.0f, 0f));
            Assert.Equal(1.0f, SkillToggleRules.MinOnSeconds);   // 常量不可删（兜底）
        }

        [Fact]
        public void MinOnThree_BlocksOff()
        {
            Assert.False(SkillToggleRules.ShouldAllowOff(2.99f, 3f));
            Assert.True(SkillToggleRules.ShouldAllowOff(3.0f, 3f));
            // 短于最短维持时退 CD 同样拒绝
            Assert.Equal(0f, SkillToggleRules.RefundSeconds(10f, 1f, 2.99f, 3f));
            Assert.Equal(10f, SkillToggleRules.RefundSeconds(10f, 1f, 3.0f, 3f));
        }

        [Fact]
        public void RefundUsesMax()
        {
            // 退 CD 门槛 = max(1.0, min_on)：min_on 低于 1.0 时仍按 1.0 收口
            Assert.False(SkillToggleRules.MeetsRefundDuration(0.99f, 0.5f));
            Assert.True(SkillToggleRules.MeetsRefundDuration(1.0f, 0.5f));
            Assert.False(SkillToggleRules.MeetsRefundDuration(2.99f, 3f));
            Assert.True(SkillToggleRules.MeetsRefundDuration(3.0f, 3f));
        }

        [Fact]
        public void ClampMinOn_DirtyToZero()
        {
            Assert.Equal(0f, SkillToggleRules.ClampMinOn(float.NaN));
            Assert.Equal(0f, SkillToggleRules.ClampMinOn(float.PositiveInfinity));
            Assert.Equal(0f, SkillToggleRules.ClampMinOn(-1f));
            Assert.Equal(3f, SkillToggleRules.ClampMinOn(3f));
            var spec = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, MinOnSeconds = -5f });
            Assert.Equal(0f, spec.MinOnSeconds);
            var spec2 = SkillToggleRules.ToConfig(new SkillDefToggleV3 { Enabled = true, MinOnSeconds = 2f });
            Assert.Equal(2f, spec2.MinOnSeconds);
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, string key, string value)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            p.Params[key] = value;
            return p;
        }
    }
}
