using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动平衡重设计批 3a（丙 · 被动计耗分）的**费率与计费锁**。
    ///
    /// <para>锁什么：① 费率表 = 校准表（α=1.00）逐键锚点 + 别名继承；② 模式权重全档 + 缺省 1.0；
    /// ③ scope 折扣只作用于三个修饰槽；④ **符号语义**（减益免费、省耐才收费）；⑤ attack_pct 同 damage_pct；
    /// ⑥ 引擎级三强制（Credits / 几何触发根层 / 设计年份 / 加成项）；⑦ 内置 504 行真引擎**零负分**
    /// 且最小裕量与审察报告同值。</para>
    /// <para>集合口径：本类经 <c>PassiveEffectRates.Rate / Cost</c> 现读进程级静态注入点
    /// （<c>RateOverrideResolver</c> / <c>AlphaResolver</c>）⇒ 必须与其它静态账本测试串行（N6 家族）。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassivePricingBatchTests
    {
        // ============================================================================================
        // ① 费率表（α=1.00）：35 槽 + 别名继承 + 校准锚点
        // ============================================================================================

        [Fact]
        public void RateTable_CoversAllThirtyFiveSlots_AndAliasInheritsFromDamage()
        {
            Assert.Equal(35, PassiveEffectRates.All.Count);
            Assert.Equal(PassiveSlotKeys.SlotCount, PassiveEffectRates.All.Count);

            // 每一行：费率 > 0；StrengthEquiv == 费率 × 内置最大用量（校准表的「内置满值耗分」列）
            for (int i = 0; i < PassiveEffectRates.All.Count; i++)
            {
                PassiveEffectRate row = PassiveEffectRates.All[i];
                Assert.True(row.RatePerUnit > 0f, row.Wire + " 费率必须为正");
                Assert.True(row.DoseMaxBuiltin > 0f, row.Wire + " 内置最大用量必须为正");
                Assert.Equal(row.RatePerUnit * row.DoseMaxBuiltin, row.StrengthEquiv, 4);
                Assert.False(string.IsNullOrEmpty(row.Note), row.Wire + " 缺 Note（量纲/口径必须写明）");
            }

            // 36 个 wire 键全都有费率（35 槽 + attack_pct 同槽），且 Text 非空（工坊 score 列单源）
            for (int i = 0; i < SkillParamRules.EffectKeys.Count; i++)
            {
                string wire = SkillParamRules.EffectKeys[i];
                float rate;
                Assert.True(PassiveEffectRates.TryGetRate(wire, out rate), "键无费率：" + wire);
                Assert.True(rate > 0f, wire);
                Assert.False(string.IsNullOrEmpty(PassiveEffectRates.Text(wire)), "缺 score 文案：" + wire);
            }

            // attack_pct 与 damage_pct 同槽 ⇒ 费率必须逐位相同（漏洞 1：免费绕过的入口）
            Assert.Equal(PassiveEffectRates.Rate("damage_pct"), PassiveEffectRates.Rate("attack_pct"));
            Assert.Equal(1f, PassiveEffectRates.Rate("attack_pct"));

            // 无槽弃用键 ⇒ 0（不是「随便给个费率」）
            Assert.Equal(0f, PassiveEffectRates.Rate("dmg_pct"));
        }

        [Fact]
        public void RateTable_CalibrationAnchors_AreLocked()
        {
            // rate_table_35.md「费率(分/单位)」列（α=1.00）——**锁字面**：任何加价/降价都会红。
            Assert.Equal(1f, PassiveEffectRates.Rate("damage_pct"));
            Assert.Equal(1f, PassiveEffectRates.Rate("hp_max_pct"));
            Assert.Equal(1f, PassiveEffectRates.Rate("res_all_pct"));
            Assert.Equal(0.9f, PassiveEffectRates.Rate("crit_chance_pct"));
            Assert.Equal(0.875f, PassiveEffectRates.Rate("attack_speed_pct"));
            Assert.Equal(13f / 12f, PassiveEffectRates.Rate("lifesteal_pct"));
            Assert.Equal(1.5f, PassiveEffectRates.Rate("spirit_regen"));
            Assert.Equal(4f / 3f, PassiveEffectRates.Rate("hp_regen"));
            Assert.Equal(5f / 6f, PassiveEffectRates.Rate("stamina_regen"));   // 乘率口径，不动主动词表
            Assert.Equal(5f / 6f, PassiveEffectRates.Rate("cooldown_pct"));
            Assert.Equal(0.75f, PassiveEffectRates.Rate("stagger_pct"));
            Assert.Equal(0.7f, PassiveEffectRates.Rate("phys_res_pct"));
            Assert.Equal(0.5f, PassiveEffectRates.Rate("move_speed_pct"));
            Assert.Equal(0.5f, PassiveEffectRates.Rate("stamina_cost_pct"));
            Assert.Equal(0.5f, PassiveEffectRates.Rate("armor_flat"));
            Assert.Equal(0.375f, PassiveEffectRates.Rate("affinity"));
            Assert.Equal(0.35f, PassiveEffectRates.Rate("hit_slow_pct"));
            Assert.Equal(0.25f, PassiveEffectRates.Rate("knockback_pct"));
            Assert.Equal(0.2f, PassiveEffectRates.Rate("hp_max_flat"));
            Assert.Equal(0.1f, PassiveEffectRates.Rate("stamina_max"));
            Assert.Equal(1f / 30f, PassiveEffectRates.Rate("carry_weight"));
            Assert.Equal(1f / 12f, PassiveEffectRates.Rate("swim_speed_pct"));
            Assert.Equal(1f / 15f, PassiveEffectRates.Rate("fall_dmg_reduce_pct"));
        }

        // ============================================================================================
        // ② 模式权重：全档 + 未列组合缺省 1.0（禁哑 0）
        // ============================================================================================

        [Fact]
        public void ModeWeight_CoversEveryLegalCombination_AndDefaultsToFullPrice()
        {
            // 2026-12-23 尘拍板（passive-condition-tiering）：触发折扣按触发机制细化分档；
            // hp_below 按 hp_pct 分档（不带 condition = 缺省 ⇒ 0.50）、ally_aura 按 include_self 细化（不带 condition = 含自己 ⇒ 0.60）。
            // 带条件的完整真值表见 tests/PassiveConditionTieringTests.cs。
            Assert.Equal(1f, PassiveEffectRates.ModeWeight(PassiveMode.Permanent, PassiveTrigger.None));
            Assert.Equal(1f, PassiveEffectRates.ModeWeight(PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive));
            Assert.Equal(0.5f, PassiveEffectRates.ModeWeight(PassiveMode.Conditional, PassiveTrigger.HpBelow));
            Assert.Equal(0.5f, PassiveEffectRates.ModeWeight(PassiveMode.Conditional, PassiveTrigger.OutOfCombat));
            Assert.Equal(0.35f, PassiveEffectRates.ModeWeight(PassiveMode.Conditional, PassiveTrigger.Backstab));
            Assert.Equal(0.5f, PassiveEffectRates.ModeWeight(PassiveMode.Event, PassiveTrigger.OnHit));
            Assert.Equal(0.45f, PassiveEffectRates.ModeWeight(PassiveMode.Event, PassiveTrigger.OnHitTaken));
            Assert.Equal(0.40f, PassiveEffectRates.ModeWeight(PassiveMode.Event, PassiveTrigger.OnKill));
            Assert.Equal(0.35f, PassiveEffectRates.ModeWeight(PassiveMode.Event, PassiveTrigger.OnBlock));
            Assert.Equal(0.30f, PassiveEffectRates.ModeWeight(PassiveMode.Event, PassiveTrigger.OnDodge));
            Assert.Equal(0.6f, PassiveEffectRates.ModeWeight(PassiveMode.Aura, PassiveTrigger.AllyAura));

            // 未登记组合（将来新增 trigger 忘了登记）⇒ 缺省全额收费，**不是 0**（0 = 白送）
            Assert.Equal(PassiveEffectRates.WeightDefault, PassiveEffectRates.ModeWeight(PassiveMode.Event, (PassiveTrigger)99));
        }

        [Fact]
        public void ModeWeight_ReachesCost()
        {
            Assert.Equal(5f, Cost(PassiveDef(PassiveMode.Conditional, PassiveTrigger.HpBelow, "damage_pct", "10")), 4);
            Assert.Equal(3.5f, Cost(PassiveDef(PassiveMode.Conditional, PassiveTrigger.Backstab, "damage_pct", "10")), 4);
            Assert.Equal(6f, Cost(PassiveDef(PassiveMode.Aura, PassiveTrigger.AllyAura, "damage_pct", "10")), 4);
            Assert.Equal(5f, Cost(PassiveDef(PassiveMode.Event, PassiveTrigger.OnHit, "damage_pct", "10")), 4);
            Assert.Equal(10f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "10")), 4);
        }

        // ============================================================================================
        // ③ scope 折扣：只打三个修饰槽（attack_pct 同槽自动覆盖），其余槽不受影响
        // ============================================================================================

        [Fact]
        public void ScopeDiscount_AppliesOnlyToScopeModifierSlots()
        {
            // 无 scope_tag：10×1.0 + 6×0.75 + 6×1.0 = 20.5
            SkillDefV3 plain = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "10");
            plain.PassiveEffects["stagger_pct"] = "6";
            plain.PassiveEffects["hp_max_pct"] = "6";
            Assert.Equal(20.5f, Cost(plain), 4);

            // 有 scope_tag：damage/stagger 走 ×0.6（6 + 2.7），hp_max_pct 不打折（6）⇒ 14.7
            SkillDefV3 scoped = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "10");
            scoped.PassiveEffects["stagger_pct"] = "6";
            scoped.PassiveEffects["hp_max_pct"] = "6";
            scoped.ScopeTag = "fire";
            Assert.Equal(14.7f, Cost(scoped), 4);

            // attack_pct 与 damage_pct 同槽 ⇒ 同样吃 scope 折扣（禁手写三键表漏掉别名）
            SkillDefV3 alias = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "attack_pct", "10");
            alias.ScopeTag = "fire";
            Assert.Equal(6f, Cost(alias), 4);
        }

        // ============================================================================================
        // ④ 符号语义：只有收益方向收费（禁 Σ|value| 对减益收费）
        // ============================================================================================

        [Fact]
        public void SymbolSemantics_DebuffsAreFree_AndOnlyGainsAreBilled()
        {
            // 普通键：负值（自减伤害）= 减益 ⇒ 0 分
            Assert.Equal(0f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "-10")), 4);
            Assert.Equal(0f, PassiveEffectRates.BillableValue(PassiveSlot.DamagePct, -10f));

            // stamina_cost_pct：负值 = 省耐（收益）才收费；正值 = 增耗（减益）免费
            Assert.Equal(3f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "stamina_cost_pct", "-6")), 4);
            Assert.Equal(0f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "stamina_cost_pct", "10")), 4);
            Assert.Equal(6f, PassiveEffectRates.BillableValue(PassiveSlot.StaminaCostPct, -6f));
            Assert.Equal(0f, PassiveEffectRates.BillableValue(PassiveSlot.StaminaCostPct, 6f));

            // 对敌槽 hit_slow：正值（减速敌人）收费，负值（加速敌人）免费
            Assert.Equal(3.5f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "hit_slow_pct", "10")), 4);
            Assert.Equal(0f, Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "hit_slow_pct", "-10")), 4);
        }

        // ============================================================================================
        // ⑤ attack_pct 槽级：同效果同价（漏洞 1 的锁）
        // ============================================================================================

        [Fact]
        public void AttackPct_CostsExactlyTheSameAsDamagePct()
        {
            float damage = Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "20"));
            float attack = Cost(PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "attack_pct", "20"));
            // 20 > 内置最大 10 ⇒ 三段累进（P2）：10×1 + 10×2 = 30（两键同槽同价）
            Assert.Equal(30f, damage, 4);
            Assert.Equal(damage, attack);
        }

        // ============================================================================================
        // ⑥ 引擎级三强制：产分 / 几何触发根层 / 设计年份 / 加成项（被动全部为 0）
        // ============================================================================================

        [Fact]
        public void EngineForcings_PassiveGetsNoCreditsNoDesignYearNoBoost()
        {
            // 设计年份：写 999 与写 0 的额度必须完全一致（引擎忽略 over_absorb_year）
            SkillDefV3 plain = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "10");
            SkillDefV3 over = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "10");
            over.OverAbsorbYear = 999;
            SkillDefBudgetEstimate a = SkillForgeBudget.Estimate(plain);
            SkillDefBudgetEstimate b = SkillForgeBudget.Estimate(over);
            Assert.Equal(a.Quota, b.Quota, 4);
            Assert.Equal(a.Total, b.Total, 4);
            Assert.Equal(0f, b.OverQuota, 4);

            // 幻影产分：cd / cost_hp / cost_spirit / cost_stamina 写在被动上不产分、也不计耗分
            // （计价缺口批 2026-12-15：魂力/体力已改为主动产分项，被动侧靠 Estimate :767 封线仍恒 0 —— 本条直接覆盖该封线）
            SkillDefV3 credits = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "10");
            credits.Cd = 20f;
            credits.CostHp = 15f;
            credits.CostSpirit = 20f;
            credits.CostStamina = 20f;
            SkillDefBudgetEstimate c = SkillForgeBudget.Estimate(credits);
            Assert.Equal(0f, c.Credits, 4);
            Assert.Equal(a.Cost, c.Cost, 4);

            // 加成项：boost_points 写在被动上不涨耗分（IsActive 不查 Kind，必须引擎级封）
            SkillDefV3 boosted = PassiveDef(PassiveMode.Permanent, PassiveTrigger.None, "damage_pct", "10");
            boosted.BoostKind = SkillBoostKind.Damage;
            boosted.BoostPoints = 20f;
            SkillDefBudgetEstimate d = SkillForgeBudget.Estimate(boosted);
            Assert.Equal(0f, d.BoostCost, 4);
            Assert.Equal(a.Cost, d.Cost, 4);

            // 单分量：Cost == 效果行耗分，几何/投送半径一律 0
            Assert.Equal(0f, a.Area, 4);
            Assert.Equal(a.Damage, a.Cost, 4);
        }

        // ============================================================================================
        // ⑦ 内置 504 真引擎零负分（零负分 = 不可削的硬证据）+ 最小裕量与审察同值
        // ============================================================================================

        [Fact]
        public void Builtin504_RealEngine_ZeroNegativeRemaining_AndMinMarginMatchesReview()
        {
            IReadOnlyList<SkillDefV3> defs = LoadDefs();
            int passive = 0;
            int negative = 0;
            int underFloor = 0;
            float minTotal = float.MaxValue;
            string minId = "";
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || def.Kind != SkillDefKind.Passive) continue;
                passive++;
                float? total = SkillForgeIntegralRules.Score(def);
                Assert.NotNull(total);
                if (total.Value < 0f) negative++;
                if (total.Value < 0.5f) underFloor++;
                if (total.Value < minTotal) { minTotal = total.Value; minId = def.SkillId; }
            }

            Assert.Equal(984, passive);
            Assert.Equal(0, negative);       // 零负分（不可削内置的硬证据）
            Assert.Equal(0, underFloor);     // 也不贴 +0.5 地板
            // 最小裕量与审察报告「+10.568 含模式折扣」同值、同一行（三键行 W15_P01a）
            // 2026-12-22 年份额度改造（额度 = 8 + 6.5×T(年)，槽 1 额度 21.0683 → **20.6882**）⇒ minTotal 10.5683 → **10.1882**（同样本行差 −0.38）。
            // [规格同步 · 2026-12-25 组合拳批] 被动放大后最小剩余 = B01_P08a 0.9981（原 W15_P01a 10.1882 不再最小）
            Assert.Equal("B01_P08a", minId);
            Assert.Equal(0.9981, Math.Round(minTotal, 4));
        }

        [Fact]
        public void Builtin504_SpotRows_ExactCosts()
        {
            IReadOnlyList<SkillDefV3> defs = LoadDefs();
            // [规格同步 · 2026-12-25 组合拳批] 数值放大且进累进段 ⇒ 实跑耗分：W15_P01a 10.5→19.683 / W06_P02a 5.95→20.826
            Assert.Equal(19.683f, CostOf(defs, "W15_P01a"), 3);
            Assert.Equal(20.826f, CostOf(defs, "W06_P02a"), 3);
        }

        // ---------------- helpers ----------------

        private static float CostOf(IReadOnlyList<SkillDefV3> defs, string skillId)
        {
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i] != null && string.Equals(defs[i].SkillId, skillId, StringComparison.Ordinal))
                {
                    return PassiveEffectRates.Cost(defs[i]);
                }
            }
            Assert.Fail("内置库找不到：" + skillId);
            return 0f;
        }

        private static float Cost(SkillDefV3 def)
        {
            return PassiveEffectRates.Cost(def);
        }

        private static SkillDefV3 PassiveDef(PassiveMode mode, PassiveTrigger trigger, string key, string value)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_price",
                WuhunId = "W01",
                Name = "计价样本",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = mode,
                PassiveTrigger = trigger,
                PassiveChance = 1f
            };
            def.PassiveEffects[key] = value;
            return def;
        }

        private static IReadOnlyList<SkillDefV3> LoadDefs([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            string root = Path.GetFullPath(Path.Combine(dir, ".."));
            string path = Path.Combine(root, "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            return result.Defs;
        }
    }
}
