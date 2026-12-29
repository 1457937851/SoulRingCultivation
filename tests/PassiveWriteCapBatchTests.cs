using System;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动平衡批 6 · **写侧帽判据的行为锁（D1 + D3）**。
    ///
    /// <para>为什么这里必须是行为锁而不是源码 token 锁（D3 的教训）：批 5 的改行守卫锁只查源码里有没有
    /// `TryGetDeclaredCap(...)` 这几个 token —— 判据被 `+1e9` 改成永不命中，token 还在、锁仍绿；
    /// 只有整块删掉才红。所以本类直接调 Core 判据（<see cref="PassiveWriteCapRules"/>）验**语义**：
    /// 加行后 f(n) 变小、已有行越帽必须整笔拒；改行越帽必须拒；键数越界必须拒。</para>
    /// </summary>
    public sealed class PassiveWriteCapBatchTests
    {
        // ============================================================================================
        // D1：新增行按 f(count+1) 判帽 + 回查已有行
        // ============================================================================================

        [Fact]
        public void AddRow_UsesCapOfTheNewRowCount_NotBaseCap()
        {
            // 1 行时 damage 帽 = 100（百分比类基础帽；f(1)=1）；新行本身合法
            SkillDefV3 def = Def();
            float cap;
            string offender;
            float offenderValue;
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateAdd(def, "damage_pct", 100f, out cap, out offender, out offenderValue));
            Assert.Equal(100f, cap, 3);

            // 2 行时 damage 帽 = 100 × 0.6 = 60 ⇒ 新行写 100 必须拒（旧版用 baseCap=100 会放行）
            def.PassiveEffects["hp_max_pct"] = "5";
            Assert.Equal(PassiveWriteCapRules.Status.RowOverCap,
                PassiveWriteCapRules.ValidateAdd(def, "damage_pct", 100f, out cap, out offender, out offenderValue));
            Assert.Equal(60f, cap, 3);
            Assert.Equal("damage_pct", offender);

            // 60 恰好贴边 ⇒ 放行（帽对称，贴边不算越）
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateAdd(def, "damage_pct", 60f, out cap, out offender, out offenderValue));
        }

        [Fact]
        public void AddRow_RechecksExistingRows_AndRefusesTheWholeWrite()
        {
            // 经典可造超帽态：先 1 行堆到顶帽 100，再加第 2 行 ⇒ f(2)=0.6，damage 帽降到 60（100 越帽）
            SkillDefV3 def = Def();
            def.PassiveEffects["damage_pct"] = "100";
            float cap;
            string offender;
            float offenderValue;
            Assert.Equal(PassiveWriteCapRules.Status.ExistingRowOverCap,
                PassiveWriteCapRules.ValidateAdd(def, "hp_max_pct", 5f, out cap, out offender, out offenderValue));
            Assert.Equal("damage_pct", offender);
            Assert.Equal(100f, offenderValue, 3);
            Assert.Equal(60f, cap, 3);   // 报的是**已有行**的新帽，面板据此提示「先把它改小」

            // 已有行在 2 键帽内 ⇒ 放行（60 ≤ 60，hp_max 5 ≤ 60）
            def.PassiveEffects["damage_pct"] = "60";
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateAdd(def, "hp_max_pct", 5f, out cap, out offender, out offenderValue));

            // 3 行时 damage 帽 50（百分比类 100×0.5）；W15_P01a 的 stagger 6 ≪ 50
            def.PassiveEffects["stagger_pct"] = "6";
            Assert.Equal(PassiveWriteCapRules.Status.ExistingRowOverCap,
                PassiveWriteCapRules.ValidateAdd(def, "armor_flat", 3f, out cap, out offender, out offenderValue));
            Assert.Equal("damage_pct", offender);   // 60 > 100×0.5=50 ⇒ 先报到它
            Assert.Equal(50f, cap, 3);
        }

        [Fact]
        public void AddRow_RowLimit_And_AliasInheritsCap()
        {
            SkillDefV3 def = Def();
            def.PassiveEffects["damage_pct"] = "5";
            def.PassiveEffects["hp_max_pct"] = "5";
            def.PassiveEffects["armor_flat"] = "1";
            float cap;
            string offender;
            float offenderValue;
            Assert.Equal(PassiveWriteCapRules.Status.RowLimit,
                PassiveWriteCapRules.ValidateAdd(def, "crit_chance_pct", 1f, out cap, out offender, out offenderValue));

            // 别名：attack_pct 与 damage_pct 同槽 ⇒ 帽/键数系数一致（禁免费绕过）
            SkillDefV3 one = Def();
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateAdd(one, "attack_pct", 100f, out cap, out offender, out offenderValue));
            Assert.Equal(100f, cap, 3);
            one.PassiveEffects["hp_max_pct"] = "5";
            Assert.Equal(PassiveWriteCapRules.Status.RowOverCap,
                PassiveWriteCapRules.ValidateAdd(one, "attack_pct", 100f, out cap, out offender, out offenderValue));
            Assert.Equal(60f, cap, 3);
        }

        [Fact]
        public void AddRow_SignSymmetric_And_NullSafe()
        {
            // 帽对称：负值同样受限（stamina_cost_pct 是百分比类 ⇒ 1 键下限 −100）
            SkillDefV3 def = Def();
            float cap;
            string offender;
            float offenderValue;
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateAdd(def, "stamina_cost_pct", -100f, out cap, out offender, out offenderValue));
            Assert.Equal(PassiveWriteCapRules.Status.RowOverCap,
                PassiveWriteCapRules.ValidateAdd(def, "stamina_cost_pct", -100.5f, out cap, out offender, out offenderValue));
            // 定值类帽：hp_regen 3×10 = 30（1 键）；越过仍拒
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateAdd(def, "hp_regen", 30f, out cap, out offender, out offenderValue));
            Assert.Equal(PassiveWriteCapRules.Status.RowOverCap,
                PassiveWriteCapRules.ValidateAdd(def, "hp_regen", 30.5f, out cap, out offender, out offenderValue));

            Assert.Equal(PassiveWriteCapRules.Status.InvalidInput,
                PassiveWriteCapRules.ValidateAdd(null, "damage_pct", 1f, out cap, out offender, out offenderValue));
            Assert.Equal(PassiveWriteCapRules.Status.InvalidInput,
                PassiveWriteCapRules.ValidateAdd(def, "", 1f, out cap, out offender, out offenderValue));
        }

        // ============================================================================================
        // D3：改已有行（行为锁，替代「只查 token」的源码锁）
        // ============================================================================================

        [Fact]
        public void EditRow_RefusesOverCap_AndAcceptsEdge()
        {
            SkillDefV3 def = Def();
            def.PassiveEffects["damage_pct"] = "100";
            def.PassiveEffects["hp_max_pct"] = "5";

            float cap;
            // 2 行 ⇒ damage 帽 60：70 拒、60 收
            Assert.Equal(PassiveWriteCapRules.Status.RowOverCap,
                PassiveWriteCapRules.ValidateEdit(def, "damage_pct", 70f, out cap));
            Assert.Equal(60f, cap, 3);
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateEdit(def, "damage_pct", 60f, out cap));

            // 1 行 ⇒ 帽 100
            SkillDefV3 one = Def();
            one.PassiveEffects["damage_pct"] = "10";
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateEdit(one, "damage_pct", 100f, out cap));
            Assert.Equal(PassiveWriteCapRules.Status.RowOverCap,
                PassiveWriteCapRules.ValidateEdit(one, "damage_pct", 100.5f, out cap));

            // 3 行 ⇒ 帽 50
            one.PassiveEffects["hp_max_pct"] = "5";
            one.PassiveEffects["armor_flat"] = "1";
            Assert.Equal(PassiveWriteCapRules.Status.Ok,
                PassiveWriteCapRules.ValidateEdit(one, "damage_pct", 50f, out cap));
            Assert.Equal(PassiveWriteCapRules.Status.RowOverCap,
                PassiveWriteCapRules.ValidateEdit(one, "damage_pct", 50.5f, out cap));
        }

        [Fact]
        public void EditRow_RefusesLegacyOverRowCount_AndEmpty()
        {
            // 存量 4 行（超键数上限的历史被动）：改值一律拒，先删行 —— 不给「改一个值就绕过」的路
            SkillDefV3 legacy = Def();
            legacy.PassiveEffects["damage_pct"] = "5";
            legacy.PassiveEffects["hp_max_pct"] = "5";
            legacy.PassiveEffects["armor_flat"] = "1";
            legacy.PassiveEffects["crit_chance_pct"] = "1";
            float cap;
            Assert.Equal(PassiveWriteCapRules.Status.RowLimit,
                PassiveWriteCapRules.ValidateEdit(legacy, "damage_pct", 5f, out cap));

            SkillDefV3 empty = Def();
            Assert.Equal(PassiveWriteCapRules.Status.InvalidInput,
                PassiveWriteCapRules.ValidateEdit(empty, "damage_pct", 1f, out cap));
        }

        [Fact]
        public void CapHint_QuotesTheCountFactorInWords()
        {
            // 两类帽单源文案：百分比类上限 100 / 定值类 = 内置最大值 × 10；键数系数现取
            Assert.Contains("百分比类上限 100 × 键数系数 1", PassiveWriteCapRules.CapHint("damage_pct", 1));
            Assert.Contains("百分比类上限 100 × 键数系数 0.6", PassiveWriteCapRules.CapHint("damage_pct", 2));
            Assert.Contains("定值类上限 = 内置最大值 × 10 × 键数系数 0.5", PassiveWriteCapRules.CapHint("carry_weight", 3));
            Assert.Contains("键数系数 0.5", PassiveWriteCapRules.CapHint("armor_flat", 3));
            // 别名与同槽一致
            Assert.Equal(PassiveWriteCapRules.CapHint("damage_pct", 2), PassiveWriteCapRules.CapHint("attack_pct", 2));
        }

        private static SkillDefV3 Def()
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_capguard",
                WuhunId = "W01",
                Name = "帽守卫样本",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f
            };
        }
    }
}
