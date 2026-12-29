using System;
using System.Collections.Generic;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 全面工坊化 · 波 0 · S4：**消费面的 Core 可测部分**（规格 full-forge-wave0-spec.md §9.1 E 组 / §4.3）。
    ///
    /// 本组只回答一个问题：**「假设统一定义回查已经返回了一条内置定义」，下游那两个规则函数能不能正常消费它？**
    ///   E1 额度闸：`SkillForgeBudget.Score(def)` 必须能算出一个**真实的**分值（不是 null、不是 0）；
    ///   E2 远端演出：`SkillCastVisualRules.Build(def, …)` 必须**不**回落 `IsFallback`；
    ///   E3 对照：`Build(null, …)` 必须回落 `IsFallback`（锁住兜底语义本身，防 E2 被改成「恒不回落」假绿）。
    ///
    /// 为什么不是端到端用例：`tests/DouluoDalu.Tests.csproj` 只 `ProjectReference` Core ⇒
    /// `SkillSystem` / `CoopSyncManager` 等宿主类型在这里加载不了。**宿主接线**（五个消费点是否真的改走
    /// `SkillDefinitionLookup`）由同片源码锁 `SkillBaselineWiringLockTests.Lock_LookupWiringIncludeBuiltin` 断言，
    /// 两半合起来才是完整证据：
    ///   源码锁证明「查的是同一条回查面」，本组证明「查到的内置定义在下游不是哑弹」。
    ///
    /// 每条用例都做**两次**：原对象一次 + JSON 往返副本一次。原因：两库的 `Find` / `LoadAll` 都发深拷贝
    /// （`SkillDefV3Json` 往返），若编解码漏字段，消费点拿到的就是「字段被清零的定义」——
    /// 预算算成 0 分（额度闸形同放行）、演出配置全空（远端只浮环）。这正是 F46-1 / F46-2 的另一种形态，
    /// 所以往返面必须与原件**同判**。
    /// </summary>
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**真读进程级静态注入面**——<see cref="SkillForgeBudget.Score"/> →
    /// <c>SkillForgeIntegralRules.Estimate</c> → 额度/槽帽 resolver；本类还直调 <c>Estimate</c>。
    /// 写者 = SkillIntegralQuotaConfigTests / SkillForgeIntegralRulesTests / SkillForgeDesignYearRulesTests
    /// ⇒ 必须挂 StaticRuntimeState 串行。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class SkillBaselineConsumptionTests
    {
        // ---------- E1：额度闸能对内置定义算分 ----------

        [Fact]
        public void Budget_ScoreOfBuiltin_Computed()
        {
            SkillDefV3 def = BuiltinDef("CUST_BUILTIN_E1");

            float? score = SkillForgeBudget.Score(def);
            Assert.True(score.HasValue, "额度闸拿到内置定义后必须能算分（null ⇒ 判据无从判断）");
            // 非真空断言：分值必须真的来自定义内容（剩余积分有限且随内容变化）。
            Assert.True(float.IsFinite(score.Value));
            Assert.Equal(SkillForgeIntegralRules.Estimate(def).Total, score.Value, 3);

            SkillDefV3 copy = RoundTrip(def);
            float? copyScore = SkillForgeBudget.Score(copy);
            Assert.True(copyScore.HasValue, "深拷贝后的内置定义仍必须能算分（编解码漏字段 ⇒ 估值静默变 0）");
            Assert.Equal(score.Value, copyScore.Value, 3);
        }

        // ---------- E2：远端演出能从内置定义解析出非回落快照 ----------

        [Fact]
        public void Visual_BuildFromBuiltin_NotFallback()
        {
            SkillDefV3 def = BuiltinDef("CUST_BUILTIN_E2");

            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(def, false, def.SkillId);
            Assert.False(spec.IsFallback, "内置定义的远端演出必须是真演出，不能回落旧演出（朋友看不到自定义特效 = F46-2）");
            Assert.Equal("fx_builtin_e2", spec.VfxPreset);
            Assert.True(spec.HasAnyCue, "有 vfx_preset 就必须算「有东西可播」，否则宿主层仍会静默不播");
            Assert.Equal("CUST_BUILTIN_E2", spec.SkillId);

            // 同判往返副本：两库发出的都是 JSON 深拷贝 ⇒ 编解码漏 vfx_preset 就等于远端恒 Fallback。
            RemoteCastVisualSpec copySpec = SkillCastVisualRules.Build(RoundTrip(def), false, def.SkillId);
            Assert.False(copySpec.IsFallback, "深拷贝后的内置定义同样不得回落 Fallback");
            Assert.Equal(spec.VfxPreset, copySpec.VfxPreset);
        }

        // ---------- E3：对照 —— 定义缺失时兜底语义不变 ----------

        [Fact]
        public void Visual_BuildFromNull_IsFallback()
        {
            RemoteCastVisualSpec spec = SkillCastVisualRules.Build(null, false, "CUST_BUILTIN_E3");
            Assert.True(spec.IsFallback, "定义查不到时必须回落旧演出（禁猜别的技能顶上）");
            Assert.False(spec.HasAnyCue);
            Assert.Equal("", spec.VfxPreset);
        }

        // ---------- 夹具 ----------

        /// <summary>
        /// 内置形态的定义：id 非基线形态（`CUST_` 前缀 + 后缀字母，D5 的「内置禁基线形态」同族），
        /// 带一条 damage 载荷（E1 算分用）与 vfx/sound 配置（E2 演出用）。
        /// 成本项全 0 ⇒ 预算总分 = 伤害分量，便于逐位断言。
        /// </summary>
        private static SkillDefV3 BuiltinDef(string skillId)
        {
            var damage = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            damage.Params["scale"] = "2";

            return new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "shared",
                Name = "内置夹具_" + skillId,
                DescAuto = true,
                Enabled = true,
                AcquireMode = SkillDefAcquireMode.Random,
                MinRing = 1,
                FixedRing = 0,
                Weight = 1f,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Slot = 0,
                DmgScale = 1f,
                Cd = 0f,
                CostSpirit = 0f,
                VfxPreset = "fx_builtin_" + skillId.Substring(skillId.Length - 2).ToLowerInvariant(),
                VfxColor = "#66CCFF",
                VfxScale = 1f,
                SoundKey = "none",
                DefVersion = 3,
                Payloads = new List<SkillDefPayloadV3> { damage },
            };
        }

        /// <summary>模拟两库 `Find` / `LoadAll` 的深拷贝语义（JSON 往返），断言编解码不吞消费所需字段。</summary>
        private static SkillDefV3 RoundTrip(SkillDefV3 def)
        {
            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 copy;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out copy, out error), "夹具往返失败：" + error);
            Assert.NotNull(copy);
            return copy;
        }
    }
}
