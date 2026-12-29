using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 施工单 F7 · D24（推荐 B，2026-12-17）：damage 免费档改为技能级（载荷组内）只发一次。
    ///
    /// 口径：同组所有 damage 块的有效倍率合计后只走一次阶梯费率（8×1.0 ≡ 单块 8.0 = 28 分）；
    /// 削韧/击退逐块合计；<c>CostComponentWithPayloads</c> 与 toggle-off 取最坏两条旁路同口径
    /// （都经 <c>PayloadCostSum</c>，off 组内按自身 Σ 只减一次 free 1.0）。
    ///
    /// 集合：调用 SkillForgeBudget.Estimate（走静态 Quota 解析器）⇒ 挂 StaticRuntimeState 串行。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillDamageFreeTierBatchTests
    {
        private static SkillDefV3 ActiveDef(float dmgScale = 1f)
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = dmgScale };
        }

        private static SkillDefPayloadV3 Damage(params string[] kv)
        {
            var p = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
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

        [Fact]
        public void Damage_EightDefaultBlocks_SameAsSingleScaleEight()
        {
            // 主洞复现：8 个缺键/默认档伤害块 = 8×1.0 ⇒ 合计 8.0 ⇒ 28 分（旧口径 0 分白嫖）；
            // 与单块 scale=8 逐位同价。
            var many = ActiveDef();
            for (int i = 0; i < 8; i++) many.Payloads.Add(Damage());

            var single = ActiveDef();
            single.Payloads.Add(Damage("scale", "8"));

            Assert.Equal(28f, EffectCost(many), 3);
            Assert.Equal(EffectCost(single), EffectCost(many), 3);
            Assert.Equal(DamageCost(8f), EffectCost(many), 3);
        }

        [Fact]
        public void Damage_MultiBlocksGainSingleFreeTierOnly()
        {
            // 2 块 1.0 + 1.0：合计 2.0 ⇒ 4 分（不是 0）；2 块 0.5 + 0.5：合计 1.0 ⇒ 仍在免费档 0 分。
            var two = ActiveDef();
            two.Payloads.Add(Damage("scale", "1"));
            two.Payloads.Add(Damage("scale", "1"));
            Assert.Equal(DamageCost(2f), EffectCost(two), 3);

            var halves = ActiveDef();
            halves.Payloads.Add(Damage("scale", "0.5"));
            halves.Payloads.Add(Damage("scale", "0.5"));
            Assert.Equal(0f, EffectCost(halves), 3);

            // 削韧/击退仍逐块计（不参与免费档聚合）：Tiered(2.0)=4 + 2 块各 stagger 2 ⇒ 2+2。
            var extra = ActiveDef();
            extra.Payloads.Add(Damage("scale", "1", "stagger", "2"));
            extra.Payloads.Add(Damage("scale", "1", "stagger", "2"));
            Assert.Equal(DamageCost(2f) + 4f, EffectCost(extra), 3);
        }

        [Fact]
        public void Damage_ComponentWithPayloads_And_ToggleOff_AggregateWithinTheirOwnGroup()
        {
            // 旁路①：CostComponentWithPayloads 同口径（同组 8×1.0 ⇒ 28）。
            var def = ActiveDef();
            Assert.Equal(28f, SkillForgeIntegralRules.CostComponentWithPayloads(def,
                new[] { Damage("scale", "1"), Damage("scale", "1"), Damage("scale", "1"), Damage("scale", "1"),
                        Damage("scale", "1"), Damage("scale", "1"), Damage("scale", "1"), Damage("scale", "1") }), 3);

            // 旁路②：toggle-off 取最坏 —— 主组 1×1.0 = 0，off 组 2×1.0 合计 2.0 ⇒ 4 ⇒ 取最坏 4。
            var toggle = ActiveDef();
            toggle.Payloads.Add(Damage("scale", "1"));
            toggle.Toggle = new SkillDefToggleV3 { Enabled = true };
            toggle.Toggle.OffPayloads.Add(Damage("scale", "1"));
            toggle.Toggle.OffPayloads.Add(Damage("scale", "1"));
            Assert.Equal(DamageCost(2f), EffectCost(toggle), 3);
        }

        [Fact]
        public void Damage_SingleBlockFreeTierStillFree()
        {
            // 既有锁 Estimate_Damage_FreeBelowOnePoint 的 B 项回归保障：单块 ≤1.0 仍 0 分。
            var one = ActiveDef();
            one.Payloads.Add(Damage("scale", "1"));
            Assert.Equal(0f, EffectCost(one), 3);

            var half = ActiveDef();
            half.Payloads.Add(Damage("scale", "0.5"));
            Assert.Equal(0f, EffectCost(half), 3);
        }
    }
}
