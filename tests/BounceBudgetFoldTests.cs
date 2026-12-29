using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 积分片 a 翻面：empower 弹射折入从「G28 伤害分量」改判为「积分耗分折入」（H6 防双计）。
    ///
    /// <para>口径（不变的部分）：弹射运行时语义 = 每次合格命中再打给最近 N 名额外目标、每名承受**同一份**载荷
    /// ⇒ 一份载荷实际产出 1+N 份。折入式 `攻击载荷耗分 × (1+bounceTargets) × 触发次数K`；
    /// 消毒/生效判据全部只调 <see cref="SkillBounceRules"/> / <see cref="SkillEmpowerRules"/> 单源。</para>
    ///
    /// <para>变了的部分：window_count / bounce_count 不再另收平价分（ScoreRule 已改「折入攻击载荷耗分」），
    /// 所以这里的期望值全部由 `CostComponentWithPayloads`（同一条积分链）+ 两个折叠因子推导，禁写第二份数字。</para>
    /// </summary>
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**真读进程级静态注入面**——<see cref="SkillForgeBudget.Estimate"/> →
    /// <c>SkillForgeIntegralRules.QuotaBreakdown</c>/<c>SlotCap</c> 读 QuotaResolver 与 SlotCapResolver。
    /// 写者 = SkillIntegralQuotaConfigTests / SkillForgeIntegralRulesTests / SkillForgeDesignYearRulesTests
    /// ⇒ 必须挂 StaticRuntimeState 串行（否则并发注入时额度/槽帽互相污染）。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class BounceBudgetFoldTests
    {
        private static SkillDefV3 Empower(int windowCount, int bounceCount, float bounceRadius)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                DmgScale = 1f,
                Delivery = SkillDelivery.Empower
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1.5";
            def.Empower = new SkillDefEmpowerV3
            {
                WindowType = SkillDefWindowType.Count,
                WindowCount = windowCount,
                BounceCount = bounceCount,
                BounceRadius = bounceRadius,
                AttackPayload = payload
            };
            return def;
        }

        /// <summary>攻击载荷的伤害当量（= 载荷 scale；测试夹具里是单 damage 块，根倍率 1）。</summary>
        private static float PayloadEquivalent(SkillDefV3 def)
        {
            float scale;
            Assert.True(float.TryParse(def.Empower.AttackPayload.Params["scale"],
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out scale));
            return scale;
        }

        /// <summary>
        /// 赋能攻击载荷折入后的期望耗分（2026-12-22 伤害当量池单源）：
        /// 载荷当量 × (1+弹射) × 触发次数，**整技能只过一次免费档** ⇒ DamageEquivalentCost(D)。
        /// 旧口径「单发各有免费档 × 折叠因子」不再成立（≤1.0 载荷旧版白送，新口径按当量池计费）。
        /// </summary>
        private static float FoldedCost(SkillDefV3 def, int hitsPerTrigger, int triggers)
        {
            return SkillForgeIntegralRules.DamageEquivalentCost(PayloadEquivalent(def) * hitsPerTrigger * triggers);
        }

        [Fact]
        public void Fold_FourBounces_CountsFiveHitsPerTrigger()
        {
            var def = Empower(4, 4, 8f);
            float expected = FoldedCost(def, 5, 4);
            Assert.True(expected > 0f);
            Assert.Equal(116f, expected, 3);   // 1.5×5×4 = 30 当量 ⇒ (30−1)×4 = 116
            Assert.Equal(expected, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Fold_RadiusUnset_StaysOneHitPerTrigger()
        {
            // 半成品配置（只写名数、半径 0）⇒ IsBounceActive 假 ⇒ 不折。
            var def = Empower(4, 4, 0f);
            Assert.Equal(FoldedCost(def, 1, 4), SkillForgeBudget.Estimate(def).EffectCost, 3);
            Assert.Equal(20f, SkillForgeBudget.Estimate(def).EffectCost, 3);   // 1.5×4 = 6 当量 ⇒ 20
            var bounced = Empower(4, 4, 8f);
            Assert.Equal(FoldedCost(bounced, 5, 4), SkillForgeBudget.Estimate(bounced).EffectCost, 3);
        }

        [Fact]
        public void Fold_BounceCountClampedToEight()
        {
            // SanitizeCount(99) = 8（上限单源）⇒ 折叠因子 1+8，不是 1+99。
            var clamped = Empower(4, 99, 8f);
            var atCap = Empower(4, SkillBounceRules.BounceCountMax, 8f);
            Assert.Equal(SkillForgeBudget.Estimate(atCap).EffectCost,
                SkillForgeBudget.Estimate(clamped).EffectCost, 3);
        }

        [Fact]
        public void Fold_MultipliesTriggerCount_NotAdds()
        {
            var def = Empower(2, 3, 6f);
            // 乘：(1+3)×2 = 8 次 ⇒ 1.5×8 = 12 当量 ⇒ (12−1)×4 = 44；加：(4+2)=6 次 ⇒ 1.5×6 = 9 当量 ⇒ 32。
            Assert.Equal(FoldedCost(def, 4, 2), SkillForgeBudget.Estimate(def).EffectCost, 3);
            Assert.Equal(44f, SkillForgeBudget.Estimate(def).EffectCost, 3);
            Assert.NotEqual(SkillForgeIntegralRules.DamageEquivalentCost(PayloadEquivalent(def) * (4f + 2f)),
                SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Baseline_W07A01a_BounceFieldsStillPresent_AndFoldStillApplies()
        {
            // 数据零改动红线：内置弹射行字段逐字保留（bounce 4 / 半径 8），折入照算。
            SkillDefV3 arrow = FindDef("W07_A01a");
            Assert.Equal(4, arrow.Empower.BounceCount);
            Assert.Equal(8f, arrow.Empower.BounceRadius);

            var e = SkillForgeBudget.Estimate(arrow);
            // 单发 ×(1+4)×触发次数 K（K 由 SkillEmpowerRules 单源给）
            // 载荷 D ×(1+4)×触发次数 K（K 由 SkillEmpowerRules 单源给），整技能只过一次免费档。
            int triggers = SkillEmpowerRules.BudgetTriggerCount(arrow.Empower);
            Assert.True(triggers > 0);
            Assert.Equal(FoldedCost(arrow, 5, triggers), e.EffectCost, 3);
            // [规格同步 · 2026-12-22 负分调值] W07_A01a 载荷 scale 1.24 → 0.21：
            // 0.21×5×4 = 4.2 当量 ⇒ (4.2−1)×4 = 12.8（95.2 → 12.8）
            Assert.Equal(12.8f, e.EffectCost, 3);
        }

        private static SkillDefV3 FindDef(string skillId, [CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
            SkillBaselineLoadResult r = SkillBaselineFile.Load(Path.Combine(root, "data", "skill_baseline_v4.json"));
            Assert.True(r.Ok, "内置库载入失败：" + r.Error);
            for (int i = 0; i < r.Defs.Count; i++)
            {
                if (string.Equals(r.Defs[i].SkillId, skillId, StringComparison.Ordinal)) return r.Defs[i];
            }
            return null;
        }
    }
}
