using System.Collections.Generic;
using System.Linq;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 片 B6-b（乙案运行期）**纯核心判据**的锁：受击投送的逐 kind 路由（damage/dot/apply_debuff → 攻击者、
    /// apply_buff → 施法者、counter_attack/parry 豁免）与窗口兜底（g5）。
    ///
    /// 为什么这几条要单独钉：宿主 `SkillReactiveDelivery` 拆两批时只调
    /// `SkillReactiveRules.SplitForReactive`，判据错一条的端内后果都是静默的 ——
    /// 把 counter_attack 当伤害投给攻击者 = 双倍反击；把 apply_buff 投给攻击者 = 给怪挂 buff；
    /// 把 damage 投给施法者 = 自伤。这三种都不会编译错、也不会抛异常。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillReactiveRoutingTests
    {
        private static SkillPrimitivePlan Compile(string delivery, string deliveryParams, string payloads)
        {
            string csv = string.Join("|", SkillCsvV2Parser.ActiveColumns) + "\n"
                + string.Join("|", new[]
                {
                    "W18_T99", "W18", "1", "强攻", "受击路由测试", "描述", "tpl",
                    "10", "20", "0", "2.0",
                    "self", "", delivery, deliveryParams, payloads, ""
                }) + "\n";

            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(csv, "test.csv", errors);
            Assert.Empty(errors);
            Assert.Single(rows);

            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(rows[0], out plan, out error), error);
            return plan;
        }

        [Fact]
        public void RouteOf_AttackerKinds_GoToAttacker()
        {
            SkillPrimitivePlan plan = Compile("instant", "reactive_window=1;window=5",
                "damage:scale=1,type=blunt;apply_debuff:stat=stun,duration=1.5;dot:scale=0.5,type=fire,duration=3");

            Assert.Equal(3, plan.Payloads.Count);
            Assert.All(plan.Payloads, p => Assert.Equal(SkillReactiveRules.ReactivePayloadRoute.Attacker,
                SkillReactiveRules.RouteOf(p)));
        }

        [Fact]
        public void RouteOf_FriendlyBuff_GoesToCaster()
        {
            SkillPrimitivePlan plan = Compile("instant", "reactive_window=1;window=5",
                "apply_buff:stat=damage_pct,value=20,duration=5");

            Assert.Single(plan.Payloads);
            Assert.Equal(SkillReactiveRules.ReactivePayloadRoute.Caster, SkillReactiveRules.RouteOf(plan.Payloads[0]));
        }

        [Fact]
        public void RouteOf_CounterAttackAndParry_AreExempt()
        {
            // 账本机制载体，不是真 buff：受击语境挂它们是「挂上瞬间弹反已发生」+ 通道④误判 + 双倍反击。
            // 一行只能声明一条 apply_buff（解析器拒重复）⇒ 两条各自编一个小计划。
            SkillPrimitivePlan counter = Compile("instant", "reactive_window=1;window=5",
                "apply_buff:stat=counter_attack,value=120,duration=5");
            SkillPrimitivePlan parry = Compile("instant", "reactive_window=1;window=5",
                "apply_buff:stat=parry,value=1,duration=5");

            Assert.Single(counter.Payloads);
            Assert.Single(parry.Payloads);
            Assert.Equal(SkillReactiveRules.ReactivePayloadRoute.None, SkillReactiveRules.RouteOf(counter.Payloads[0]));
            Assert.Equal(SkillReactiveRules.ReactivePayloadRoute.None, SkillReactiveRules.RouteOf(parry.Payloads[0]));
        }

        [Fact]
        public void SplitForReactive_KeepsOrderAndClearsBothBuffers()
        {
            SkillPrimitivePlan plan = Compile("instant", "reactive_window=1;window=5",
                "damage:scale=1,type=blunt;apply_debuff:stat=stun,duration=1.5;"
                + "apply_buff:stat=damage_pct,value=20,duration=5");

            var toAttacker = new List<PayloadPlan> { null };
            var toCaster = new List<PayloadPlan> { null };

            SkillReactiveRules.SplitForReactive(plan.Payloads, toAttacker, toCaster);

            Assert.True(toAttacker.Count == 2, "damage + apply_debuff 都应进攻击者批");   // 原顺序
            Assert.Single(toCaster);   // 只有 damage_pct 那条真 buff
            Assert.Equal(SkillPayloadKind.Damage, toAttacker[0].Kind);
            Assert.Equal(SkillPayloadKind.ApplyDebuff, toAttacker[1].Kind);
            Assert.Equal(SkillPayloadKind.ApplyBuff, toCaster[0].Kind);
            // 两批条数 = 全部块（不丢不重；本计划无豁免块）
            Assert.Equal(plan.Payloads.Count, toAttacker.Count + toCaster.Count);
        }

        [Fact]
        public void SplitForReactive_ExemptBlocksGoToNeitherBatch()
        {
            // 只有 counter_attack 一条：两批必须都是空的（不是「落到默认批」——那会变成自伤或双倍反击）。
            SkillPrimitivePlan plan = Compile("instant", "reactive_window=1;window=5",
                "apply_buff:stat=counter_attack,value=120,duration=5");

            var toAttacker = new List<PayloadPlan>();
            var toCaster = new List<PayloadPlan>();
            SkillReactiveRules.SplitForReactive(plan.Payloads, toAttacker, toCaster);

            Assert.Empty(toAttacker);
            Assert.Empty(toCaster);
        }

        [Theory]
        [InlineData(0f, 5f)]
        [InlineData(-3f, 5f)]
        [InlineData(float.NaN, 5f)]
        [InlineData(float.PositiveInfinity, 5f)]
        [InlineData(0.8f, 0.8f)]
        [InlineData(10f, 10f)]
        public void SanitizeWindow_FallsBackToDefaultOnlyWhenMissingOrDirty(float raw, float expected)
        {
            Assert.Equal(expected, SkillReactiveRules.SanitizeWindow(raw), 3);
        }

        [Fact]
        public void WithPayloads_KeepsEveryOtherFieldByReference()
        {
            SkillPrimitivePlan plan = Compile("instant", "reactive_window=1;window=5",
                "damage:scale=1,type=blunt;apply_buff:stat=damage_pct,value=20,duration=5");

            var onlyDamage = plan.Payloads.Where(p => p.Kind == SkillPayloadKind.Damage).ToArray();
            SkillPrimitivePlan split = plan.WithPayloads(onlyDamage);

            Assert.Same(plan.Delivery, split.Delivery);
            Assert.Same(plan.Targeting, split.Targeting);
            Assert.Same(plan.Extras, split.Extras);
            Assert.Equal(plan.DmgScale, split.DmgScale, 3);
            Assert.Equal(plan.SkillId, split.SkillId);
            Assert.Single(split.Payloads);
            Assert.Equal(2, plan.Payloads.Count);   // 原计划不被改写
        }
    }
}
