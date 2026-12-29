using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 施工单 F7 · D24（推荐 A，2026-12-17）＋ D27 item10 计价侧：
    /// 计价缺键 / 写 0 / 负值对齐运行期回退。
    ///
    /// 锁面：
    ///   · damage 缺/0/负 scale → 1.0（运行期 ComputePayloadCoeff fallbackScale=1f）；
    ///   · dot 缺/0/负 scale → SkillPayloadScaleRules.DefaultDotTickScale(0.35)（运行期 ExecuteDot）；
    ///   · apply_buff 缺/0 value → 10（parry → 1）；OneShot 分支不吃回退（内置 W18_A08a hit_immune 保持 3 分）；
    ///   · apply_debuff slow / vuln / armor_break 缺/0/负 value → DefaultSlowPct(40) / DefaultVulnPct(20)
    ///     （单源引用，禁另造数字）。
    ///
    /// 集合：调用 SkillForgeBudget.Estimate（走静态 Quota/分母解析器）⇒ 挂 StaticRuntimeState 串行。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillPricingFallbackBatchTests
    {
        private static SkillDefV3 ActiveDef(float dmgScale = 1f)
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = dmgScale };
        }

        private static SkillDefPayloadV3 Payload(SkillPayloadKind kind, params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = kind };
            for (int i = 0; i + 1 < kv.Length; i += 2) p.Params[kv[i]] = kv[i + 1];
            return p;
        }

        private static float EffectCost(SkillDefV3 def)
        {
            return SkillForgeBudget.Estimate(def).EffectCost;
        }

        private static float DamageCost(float effectiveScale)
        {
            // 伤害当量池单源：前 1.0 当量免费，之后每 1.0 当量 −4 分。
            return SkillForgeIntegralRules.DamageEquivalentCost(effectiveScale);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("0")]
        [InlineData("-1")]
        public void Damage_MissingOrNonPositiveScale_FallsBackToRuntimeOne(string rawScale)
        {
            // 用根倍率 2 把「回退 1.0」放大成可观测差价：1.0×2 = 2.0 ⇒ 4 分（旧口径缺键按 0 ⇒ 0 分）。
            var def = ActiveDef(dmgScale: 2f);
            var p = Payload(SkillPayloadKind.Damage);
            if (rawScale != null) p.Params["scale"] = rawScale;
            def.Payloads.Add(p);
            Assert.Equal(DamageCost(2f), EffectCost(def), 3);
        }

        [Fact]
        public void Damage_MissingScale_IsPricedAsOneNotZero()
        {
            // 根倍率 2 + 缺 scale ⇒ 2.0 ⇒ 4；显式写 scale=2 同价（证「缺键 = 1.0」而非 0）。
            var missing = ActiveDef(dmgScale: 2f);
            missing.Payloads.Add(Payload(SkillPayloadKind.Damage));
            var explicitOne = ActiveDef(dmgScale: 2f);
            explicitOne.Payloads.Add(Payload(SkillPayloadKind.Damage, "scale", "1"));
            Assert.Equal(EffectCost(explicitOne), EffectCost(missing), 3);
            Assert.Equal(DamageCost(2f), EffectCost(missing), 3);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("0")]
        [InlineData("-0.5")]
        public void Dot_MissingOrNonPositiveScale_FallsBackToDefaultTickScale(string rawScale)
        {
            var def = ActiveDef();
            var p = Payload(SkillPayloadKind.Dot, "duration", "5", "interval", "1");
            if (rawScale != null) p.Params["scale"] = rawScale;
            def.Payloads.Add(p);

            // 2026-12-22 伤害当量池：DOT 0.35×5 跳×0.9 = 1.575 当量 ⇒ (1.575−1)×4 = 2.3 分（旧 7 分）。
            float expected = SkillForgeIntegralRules.DamageEquivalentCost(
                SkillPayloadScaleRules.DefaultDotTickScale * 5f * SkillIntegralRates.DotEquivalentDiscount);
            Assert.Equal(2.3f, expected, 3);
            Assert.Equal(expected, EffectCost(def), 3);

            var explicitScale = ActiveDef();
            explicitScale.Payloads.Add(Payload(SkillPayloadKind.Dot, "scale", "0.35", "duration", "5", "interval", "1"));
            Assert.Equal(EffectCost(explicitScale), EffectCost(def), 3);
        }

        [Fact]
        public void Buff_MissingOrZeroValue_FallsBackToRuntimeTen()
        {
            float denom = SkillForgeIntegralRules.Denominator("damage_pct");
            float expected = 10f * 5f / denom;
            foreach (string rawValue in new[] { null, "0" })
            {
                var def = ActiveDef();
                var p = Payload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "duration", "5");
                if (rawValue != null) p.Params["value"] = rawValue;
                def.Payloads.Add(p);
                Assert.Equal(expected, EffectCost(def), 3);
            }

            var explicitValue = ActiveDef();
            explicitValue.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "damage_pct", "value", "10", "duration", "5"));
            Assert.Equal(expected, EffectCost(explicitValue), 3);
        }

        [Fact]
        public void Buff_ParryAndOneShot_DoNotUseTenFallback()
        {
            // parry → 1（不是 10）；OneShot 分支（hit_immune/death_ward）不吃回退：
            // 内置 W18_A08a hit_immune 缺 value 必须仍按一次性 3 分（若回退成 10 次会变 30 分 ⇒ 内置位移）。
            var parryMissing = ActiveDef();
            parryMissing.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "parry"));
            var parryOne = ActiveDef();
            parryOne.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "parry", "value", "1"));
            Assert.Equal(SkillIntegralRates.OneShotDefenseCostPerUse, EffectCost(parryMissing), 3);
            Assert.Equal(EffectCost(parryOne), EffectCost(parryMissing), 3);

            var hitImmuneMissing = ActiveDef();
            hitImmuneMissing.Payloads.Add(Payload(SkillPayloadKind.ApplyBuff, "stat", "hit_immune"));
            Assert.Equal(SkillIntegralRates.OneShotDefenseCostPerUse, EffectCost(hitImmuneMissing), 3);
        }

        [Fact]
        public void Debuff_SlowVulnArmorBreak_MissingOrNonPositiveValue_FallsBackToRuntimeDefaults()
        {
            foreach (string rawValue in new[] { null, "0", "-5" })
            {
                var slow = ActiveDef();
                var ps = Payload(SkillPayloadKind.ApplyDebuff, "stat", "slow", "duration", "2");
                if (rawValue != null) ps.Params["value"] = rawValue;
                slow.Payloads.Add(ps);
                Assert.Equal(SkillPayloadScaleRules.DefaultSlowPct * 2f / SkillIntegralRates.DebuffSlowDenominator,
                    EffectCost(slow), 3);

                foreach (string wire in new[] { "vuln", "armor_break" })
                {
                    var d = ActiveDef();
                    var pv = Payload(SkillPayloadKind.ApplyDebuff, "stat", wire, "duration", "2");
                    if (rawValue != null) pv.Params["value"] = rawValue;
                    d.Payloads.Add(pv);
                    Assert.Equal(SkillPayloadScaleRules.DefaultVulnPct * 2f / SkillIntegralRates.DebuffVulnDenominator,
                        EffectCost(d), 3);
                }
            }
        }
    }
}
