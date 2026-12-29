using System;
using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// C 波 · S6 · C7（多段跳）**Core 规则测试**（规格 §7.6）：
    /// 键名单源 / 归一钳制 / 空中跳裁决（魂不足/次数 0/竖直速度不叠加）/ 按键边沿门 /
    /// 次数回满门 / 载荷解析 + lint 出码。
    ///
    /// <para><b>宿主面</b>（Character.Jump Prefix 门序、扣魂、ForceJump）在
    /// <see cref="AirJumpLockTests"/> 源码锁；端内验收（空中连按 2 次上台阶、第 3 次提示、
    /// 落地后走两步仍回满、魂力耗尽自动停）归串行回归。</para>
    /// </summary>
    public sealed class AirJumpRulesTests
    {
        // ============================================================================================
        // 一、键名与缺省
        // ============================================================================================

        [Fact]
        public void Keys_AreExactlyTheSpecThree_AndPrefixed()
        {
            Assert.Equal("air_jump_count", AirJumpRules.CountKey);
            Assert.Equal("air_jump_spirit", AirJumpRules.SpiritKey);
            Assert.Equal("air_jump_up_speed", AirJumpRules.UpSpeedKey);
            // 前缀族（规格 §0.3-4：与投送域 `count` 不同名，不引入同键名双域）
            Assert.All(new[] { AirJumpRules.CountKey, AirJumpRules.SpiritKey, AirJumpRules.UpSpeedKey },
                k => Assert.StartsWith("air_jump_", k, StringComparison.Ordinal));
        }

        [Fact]
        public void Defaults_MatchA7()
        {
            Assert.Equal(2, AirJumpRules.DefaultCount);
            Assert.Equal(20f, AirJumpRules.DefaultSpiritCost, 4);
            Assert.Equal(7f, AirJumpRules.DefaultUpSpeed, 4);
            Assert.Equal(1, AirJumpRules.MinCount);
            Assert.Equal(5, AirJumpRules.MaxCount);
            Assert.Equal(3f, AirJumpRules.MinUpSpeed, 4);
            Assert.Equal(12f, AirJumpRules.MaxUpSpeed, 4);
        }

        // ============================================================================================
        // 二、归一钳制
        // ============================================================================================

        [Fact]
        public void EffectiveCount_SanitizesAndClamps()
        {
            Assert.Equal(AirJumpRules.DefaultCount, AirJumpRules.EffectiveCount(0));   // 未声明哨兵 ⇒ 缺省
            Assert.Equal(AirJumpRules.DefaultCount, AirJumpRules.EffectiveCount(-3));  // 负 ⇒ 缺省
            Assert.Equal(AirJumpRules.MaxCount, AirJumpRules.EffectiveCount(9));       // 9 段 ⇒ 钳 5
            Assert.Equal(4, AirJumpRules.EffectiveCount(4));
        }

        [Fact]
        public void EffectiveSpiritCost_Sanitizes_AndZeroIsFree()
        {
            Assert.Equal(AirJumpRules.DefaultSpiritCost, AirJumpRules.EffectiveSpiritCost(float.NaN), 4);
            Assert.Equal(AirJumpRules.DefaultSpiritCost, AirJumpRules.EffectiveSpiritCost(float.PositiveInfinity), 4);
            Assert.Equal(0f, AirJumpRules.EffectiveSpiritCost(-5f), 4);   // 负 ⇒ 0（免费）
            Assert.Equal(30f, AirJumpRules.EffectiveSpiritCost(30f), 4);
        }

        [Fact]
        public void EffectiveUpSpeed_SanitizesAndClamps()
        {
            Assert.Equal(AirJumpRules.DefaultUpSpeed, AirJumpRules.EffectiveUpSpeed(float.NaN), 4);
            Assert.Equal(AirJumpRules.MinUpSpeed, AirJumpRules.EffectiveUpSpeed(0.5f), 4);
            Assert.Equal(AirJumpRules.MaxUpSpeed, AirJumpRules.EffectiveUpSpeed(99f), 4);
            Assert.Equal(8f, AirJumpRules.EffectiveUpSpeed(8f), 4);
        }

        // ============================================================================================
        // 三、裁决（G1/G2 的算术单源）
        // ============================================================================================

        [Fact]
        public void Resolve_Allowed_PaysCostAndUsesUpSpeedWhenItIsHigher()
        {
            AirJumpDecision d = AirJumpRules.ResolveAirJump(100f, 20f, 2, 7f, 3f);
            Assert.True(d.Allowed);
            Assert.Equal(AirJumpDenyReason.None, d.Reason);
            Assert.Equal(20f, d.SpendSpirit, 4);
            Assert.Equal(7f, d.NewVerticalVel, 4);
        }

        [Fact]
        public void Resolve_Allowed_NeverStacksVerticalVelocity()
        {
            // 规格 R2：竖直速度取 max（当前 > 目标 ⇒ 保留当前），否则连跳线性累加 = 无限升高
            AirJumpDecision d = AirJumpRules.ResolveAirJump(100f, 20f, 2, 7f, 11f);
            Assert.True(d.Allowed);
            Assert.Equal(11f, d.NewVerticalVel, 4);
        }

        [Fact]
        public void Resolve_NoCharges_DeniesWithoutSpending()
        {
            AirJumpDecision d = AirJumpRules.ResolveAirJump(100f, 20f, 0, 7f, 3f);
            Assert.False(d.Allowed);
            Assert.Equal(AirJumpDenyReason.NoCharges, d.Reason);
            Assert.Equal(0f, d.SpendSpirit, 4);
        }

        [Fact]
        public void Resolve_NoSpirit_DeniesWhenSpiritBelowCost()
        {
            AirJumpDecision d = AirJumpRules.ResolveAirJump(15f, 20f, 2, 7f, 3f);
            Assert.False(d.Allowed);
            Assert.Equal(AirJumpDenyReason.NoSpirit, d.Reason);
            Assert.Equal(0f, d.SpendSpirit, 4);
        }

        [Fact]
        public void Resolve_DirtySpiritReading_DeniesAsNoSpirit()
        {
            AirJumpDecision d = AirJumpRules.ResolveAirJump(float.NaN, 20f, 2, 7f, 3f);
            Assert.False(d.Allowed);
            Assert.Equal(AirJumpDenyReason.NoSpirit, d.Reason);
        }

        [Fact]
        public void Resolve_FreeJump_ZeroCostStillAllowed()
        {
            AirJumpDecision d = AirJumpRules.ResolveAirJump(0f, 0f, 2, 7f, 3f);
            Assert.True(d.Allowed);   // 0 魂 + 0 费 = 免费跳（air_jump_spirit=0 的合法写法）
            Assert.Equal(0f, d.SpendSpirit, 4);
        }

        // ============================================================================================
        // 四、按键边沿门（一次按压只花一段）
        // ============================================================================================

        [Fact]
        public void IsPressAllowed_RequiresButtonDownEdge()
        {
            // 按住（非本帧新按下）⇒ 不放行 —— 变异「删掉 buttonDown 门」会让按住时每帧烧一段（双重扣费）
            Assert.False(AirJumpRules.IsPressAllowed(false, 10f, float.NegativeInfinity));
        }

        [Fact]
        public void IsPressAllowed_FirstPressIsAllowed()
        {
            Assert.True(AirJumpRules.IsPressAllowed(true, 10f, float.NegativeInfinity));
        }

        [Fact]
        public void IsPressAllowed_EnforcesMinInterval()
        {
            // 0.15s 内的连按 ⇒ 拒（原版空中无分支 ⇒ 放行原版等价无事，不烧第二段）
            Assert.False(AirJumpRules.IsPressAllowed(true, 10f, 10f - AirJumpRules.MinPressIntervalSeconds + 0.01f));
            Assert.True(AirJumpRules.IsPressAllowed(true, 10f, 9.8f)); // 间隔 0.2s ≥ 0.15s
        }

        [Fact]
        public void IsPressAllowed_DirtyClock_Denies()
        {
            Assert.False(AirJumpRules.IsPressAllowed(true, float.NaN, float.NegativeInfinity));
        }

        // ============================================================================================
        // 五、次数回满门（G3）
        // ============================================================================================

        [Fact]
        public void ShouldResetCharges_GroundSwimAttachShip_AllCountAsLanding()
        {
            Assert.True(AirJumpRules.ShouldResetCharges(true, false, false, false));   // 地面
            Assert.True(AirJumpRules.ShouldResetCharges(false, true, false, false));   // 游泳
            Assert.True(AirJumpRules.ShouldResetCharges(false, false, true, false));   // 附着（船/梯）
            Assert.True(AirJumpRules.ShouldResetCharges(false, false, false, true));   // 附着到船
            Assert.False(AirJumpRules.ShouldResetCharges(false, false, false, false)); // 纯空中
        }

        [Fact]
        public void DenyReasonText_HasHumanTextForBothReasons()
        {
            Assert.Contains("次数", AirJumpRules.DenyReasonText(AirJumpDenyReason.NoCharges));
            Assert.Contains("魂力", AirJumpRules.DenyReasonText(AirJumpDenyReason.NoSpirit));
            Assert.Equal("", AirJumpRules.DenyReasonText(AirJumpDenyReason.None));
        }

        // ============================================================================================
        // 六、载荷解析
        // ============================================================================================

        [Fact]
        public void Payload_Resolve_AllKeysDefaultWhenMissing()
        {
            var plan = PlanWith(Payload(SkillPayloadKind.AirJump, Map()));
            AirJumpSpec spec = AirJumpPayload.ResolveFromPlan(plan);

            Assert.Equal(AirJumpRules.DefaultCount, spec.Count);
            Assert.Equal(AirJumpRules.DefaultSpiritCost, spec.SpiritCost, 4);
            Assert.Equal(AirJumpRules.DefaultUpSpeed, spec.UpSpeed, 4);
        }

        [Fact]
        public void Payload_Resolve_ReadsAllThreeKeys_LegalValuesOnly()
        {
            // 语法层会硬拒脏值（count 越界/负魂耗都编译失败）⇒ 脏值归一只能由 Effective* 函数承担
            // （已单独测）；这里验「合法边界值」的透传。
            var plan = PlanWith(Payload(SkillPayloadKind.AirJump, Map(
                ("air_jump_count", "5"), ("air_jump_spirit", "0"), ("air_jump_up_speed", "12"))));
            AirJumpSpec spec = AirJumpPayload.ResolveFromPlan(plan);

            Assert.Equal(5, spec.Count);
            Assert.Equal(0f, spec.SpiritCost, 4);
            Assert.Equal(12f, spec.UpSpeed, 4);
        }

        [Fact]
        public void Payload_SyntaxRejectsDirtyValuesAtCompileTime()
        {
            // 换包边界（规格 §0.4）：脏值在语法层整条拒收（不是静默钳制）
            SkillDefV3 def = Def();
            def.Payloads.Add(Payload(SkillPayloadKind.AirJump, Map(("air_jump_count", "9"))));
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillDefV3Migrator.TryCompile(def, out plan, out error));
            Assert.Contains("air_jump_count", error);
        }

        [Fact]
        public void Payload_TryFind_FalseWhenNoAirJumpBlock()
        {
            PayloadPlan found;
            Assert.False(AirJumpPayload.TryFind(PlanWith(Payload(SkillPayloadKind.Damage, Map(("scale", "1")))), out found));
            Assert.False(AirJumpPayload.TryFind(null, out found));
        }

        // ============================================================================================
        // 七、lint 出码（C7 两条：红 air_jump_bad_count / 黄 air_jump_without_toggle）
        // ============================================================================================

        [Fact]
        public void Lint_AirJumpBadCount_IsRed_ForZeroOverflowAndNonInteger()
        {
            SkillDefV3 zero = Def();
            zero.Payloads.Add(Payload(SkillPayloadKind.AirJump, Map(("air_jump_count", "0"))));
            SkillDefLintIssue issue0 = SkillDefV3Lint.LintSingle(zero).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.RAirJumpBadCount);
            Assert.NotNull(issue0);
            Assert.Equal(SkillDefLintSeverity.Red, issue0.Severity);
            Assert.Equal("payloads[0].params", issue0.Field);
            Assert.Contains("1", issue0.Suggestion);
            Assert.Contains("5", issue0.Suggestion);

            SkillDefV3 overflow = Def();
            overflow.Payloads.Add(Payload(SkillPayloadKind.AirJump, Map(("air_jump_count", "9"))));
            Assert.Contains(SkillDefV3Lint.LintSingle(overflow).Issues,
                i => i.Code == SkillDefV3Lint.RAirJumpBadCount);

            SkillDefV3 text = Def();
            text.Payloads.Add(Payload(SkillPayloadKind.AirJump, Map(("air_jump_count", "many"))));
            Assert.Contains(SkillDefV3Lint.LintSingle(text).Issues,
                i => i.Code == SkillDefV3Lint.RAirJumpBadCount);
        }

        [Fact]
        public void Lint_AirJumpBadCount_DoesNotFire_ForValidOrMissing()
        {
            SkillDefV3 ok = Def();
            ok.Payloads.Add(Payload(SkillPayloadKind.AirJump, Map(("air_jump_count", "3"))));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(ok).Issues,
                i => i.Code == SkillDefV3Lint.RAirJumpBadCount);

            SkillDefV3 missing = Def();
            missing.Payloads.Add(Payload(SkillPayloadKind.AirJump, Map()));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(missing).Issues,
                i => i.Code == SkillDefV3Lint.RAirJumpBadCount);
        }

        [Fact]
        public void Lint_AirJumpWithoutToggle_IsYellow_AndSilentWithToggle()
        {
            SkillDefV3 def = Def();
            def.Payloads.Add(Payload(SkillPayloadKind.AirJump, Map()));

            SkillDefLintIssue issue = SkillDefV3Lint.LintSingle(def).Issues
                .FirstOrDefault(i => i.Code == SkillDefV3Lint.YAirJumpWithoutToggle);

            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Yellow, issue.Severity);
            Assert.Equal("payloads[0].params", issue.Field);
            Assert.Contains("开关", issue.Message);

            def.Toggle = new SkillDefToggleV3 { Enabled = true };
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YAirJumpWithoutToggle);
        }

        [Fact]
        public void Lint_NeitherCode_FiresOnOtherPayloadKinds()
        {
            SkillDefV3 def = Def();
            def.Payloads.Add(Payload(SkillPayloadKind.Damage, Map(("scale", "1"), ("air_jump_count", "9"))));

            var issues = SkillDefV3Lint.LintSingle(def).Issues;
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.RAirJumpBadCount);
            Assert.DoesNotContain(issues, i => i.Code == SkillDefV3Lint.YAirJumpWithoutToggle);
        }

        // ============================================================================================
        // 工具
        // ============================================================================================

        private static SkillDefV3 Def()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_C7_TEST",
                WuhunId = "W11",
                School = "控制",
                Name = "多段跳单测",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Enabled = true,
                DmgScale = 0f,
                DefVersion = 3
            };
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, Dictionary<string, string> parameters)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            if (parameters != null)
            {
                foreach (KeyValuePair<string, string> kv in parameters) p.Params[kv.Key] = kv.Value;
            }
            return p;
        }

        private static Dictionary<string, string> Map(params (string Key, string Value)[] pairs)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < pairs.Length; i++) map[pairs[i].Key] = pairs[i].Value;
            return map;
        }

        private static SkillPrimitivePlan PlanWith(params SkillDefPayloadV3[] payloads)
        {
            SkillDefV3 def = Def();
            if (payloads != null)
            {
                for (int i = 0; i < payloads.Length; i++) def.Payloads.Add(payloads[i]);
            }
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillDefV3Migrator.TryCompile(def, out plan, out error), error);
            return plan;
        }
    }
}
