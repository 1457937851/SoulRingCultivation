using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 四条原 provisional Unpriced 属性转正锁定（2026-12-26 尘拍板）：
    /// hit_slow_pct ÷40、attack_pct ÷20、knockback_immune 一次性 3、damage_taken_flat ÷200。
    /// 锁面：
    ///   ① 引擎走 BuffStatCost 标准分支（Percent / OneShot / Flat），默认分母下结果与原 provisional 数值逐位一致；
    ///   ② 分母改动经 cfg 注入点（StatDenominatorResolver）生效——证明确已走标准分母路径而非专属常量；
    ///   ③ 弃用键 block_stun 保持 Unpriced 显式免费 0。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class UnpricedStatRatesPromotionTests : IDisposable
    {
        public void Dispose()
        {
            SkillForgeIntegralRules.StatDenominatorResolver = null;
            SkillForgeIntegralRules.SlotCapResolver = null;
        }

        private static SkillDefV3 BuffDef(string stat, string value, string duration = null)
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            payload.Params["stat"] = stat;
            if (value != null) payload.Params["value"] = value;
            if (duration != null) payload.Params["duration"] = duration;
            def.Payloads.Add(payload);
            return def;
        }

        private static float Cost(string stat, string value, string duration = null)
        {
            return SkillForgeIntegralRules.Estimate(BuffDef(stat, value, duration)).Cost;
        }

        [Fact]
        public void FourPromotedStats_UseStandardBranch_WithUnchangedNumbers()
        {
            // hit_slow_pct：Percent 40（duration 缺省 ⇒ BuffDuration 地板 1s；8/40 = 0.2，与旧 provisional 同值）
            Assert.Equal(8f / 40f, Cost("hit_slow_pct", "8"), 4);
            // attack_pct：Percent 20（20×1/20 = 1，与旧 20/20 同值）
            Assert.Equal(1f, Cost("attack_pct", "20", "1"), 4);
            // knockback_immune：OneShot 3（缺 value / value=0 ⇒ uses=1 ⇒ 3，与旧常量 3 同值）
            Assert.Equal(3f, Cost("knockback_immune", null), 4);
            Assert.Equal(SkillIntegralRates.OneShotDefenseCostPerUse, Cost("knockback_immune", "0"), 4);
            // damage_taken_flat：Flat 200（100/200 = 0.5，与旧 provisional 同值）
            Assert.Equal(0.5f, Cost("damage_taken_flat", "100"), 4);
        }

        [Fact]
        public void PromotedStats_FollowCfgDenominatorResolver()
        {
            // 走标准分支的实证：cfg 注入点能改四条的计算结果（旧 UnpricedStatCost 专属常量不吃注入）
            SkillForgeIntegralRules.StatDenominatorResolver = wire =>
                wire == "hit_slow_pct" ? 20f :
                wire == "attack_pct" ? 10f :
                wire == "damage_taken_flat" ? 100f : (float?)null;
            Assert.Equal(8f / 20f, Cost("hit_slow_pct", "8"), 4);
            Assert.Equal(20f / 10f, Cost("attack_pct", "20", "1"), 4);
            Assert.Equal(100f / 100f, Cost("damage_taken_flat", "100"), 4);
        }

        [Fact]
        public void BlockStun_StaysExplicitlyFreeZero()
        {
            Assert.Equal(0f, Cost(SkillReactiveRules.BlockStunKey, "5", "3"), 4);
        }
    }
}
