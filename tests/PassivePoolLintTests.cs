using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动入池波 · S3：passive_effects / passive_condition / scope_tag 三键的 lint 判据测试（passive-pool-spec §4）。
    /// 四块：① 17 码逐码命中/不命中（红黄分档 = 拍板⑤）；② 判据单源锁（lint 源码里禁出现第二份白名单/值域表）；
    /// ③ 504 行零误伤锁（CSV → V3 → lint：红必须 0、passive_* 前缀黄必须 0）；④ 本地化成对/零死键锁。
    /// 变异测试不落本文件（按报告流程手工变异实跑还原）。
    /// </summary>
    public sealed class PassivePoolLintTests
    {
        // ============================================================================================
        // 夹具
        // ============================================================================================

        /// <summary>效果型被动（默认 def_version=2、mode=permanent/trigger=none、chance=1）。</summary>
        private static SkillDefV3 EffectPassive(string id = "dd_custom_effect_passive")
        {
            return new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = id,
                WuhunId = "W01",
                Name = "效果被动",
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f,
                PassiveEffects = new Dictionary<string, string>(StringComparer.Ordinal) { { "hp_regen", "2" } }
            };
        }

        private static Dictionary<string, string> Dict(params string[] kv)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < kv.Length; i += 2) map[kv[i]] = kv[i + 1];
            return map;
        }

        private static List<SkillDefLintIssue> WithCode(SkillDefLintReport report, string code)
        {
            var hits = new List<SkillDefLintIssue>();
            for (int i = 0; i < report.Issues.Count; i++)
            {
                if (string.Equals(report.Issues[i].Code, code, StringComparison.Ordinal)) hits.Add(report.Issues[i]);
            }
            return hits;
        }

        private static void AssertRed(SkillDefV3 def, string code, string field)
        {
            List<SkillDefLintIssue> hits = WithCode(SkillDefV3Lint.LintSingle(def), code);
            Assert.True(hits.Count == 1, "期望恰好 1 条红 " + code + "，实得 " + hits.Count + " 条");
            Assert.Equal(SkillDefLintSeverity.Red, hits[0].Severity);
            Assert.Equal(field, hits[0].Field);
            Assert.DoesNotContain("{", hits[0].Message);       // L.F 格式化失败会回落裸占位符
            Assert.DoesNotContain("forge_", hits[0].Message);
        }

        private static void AssertEmpty(List<SkillDefLintIssue> hits)
        {
            Assert.True(hits.Count == 0, "期望 0 条，实得 " + hits.Count + " 条");
        }

        private static void AssertYellow(SkillDefV3 def, string code, string field)
        {
            List<SkillDefLintIssue> hits = WithCode(SkillDefV3Lint.LintSingle(def), code);
            Assert.True(hits.Count == 1, "期望恰好 1 条黄 " + code + "，实得 " + hits.Count + " 条");
            Assert.Equal(SkillDefLintSeverity.Yellow, hits[0].Severity);
            Assert.Equal(field, hits[0].Field);
            Assert.DoesNotContain("{", hits[0].Message);
            Assert.DoesNotContain("forge_", hits[0].Message);
        }

        private static void AssertNone(SkillDefV3 def, string code)
        {
            Assert.Empty(WithCode(SkillDefV3Lint.LintSingle(def), code));
        }

        // ============================================================================================
        // 一、passive_effects_required（红 L1）：空效果容器 + 无 passive_link ⇒ 必然无感
        // ============================================================================================

        [Fact]
        public void PassiveEffectsRequired_Red_WhenNoEffectsAndNoLink()
        {
            var empty = EffectPassive();
            empty.PassiveEffects = new Dictionary<string, string>(StringComparer.Ordinal);
            AssertRed(empty, SkillDefV3Lint.RPassiveEffectsRequired, "passive_effects");

            // 只写条件/标签也算无载荷（没有数值可落槽，规格 §2.2 E3 同判据）
            var condOnly = EffectPassive();
            condOnly.PassiveEffects = new Dictionary<string, string>(StringComparer.Ordinal);
            condOnly.PassiveMode = PassiveMode.Conditional;
            condOnly.PassiveTrigger = PassiveTrigger.HpBelow;
            condOnly.PassiveCondition = Dict("hp_pct", "40");
            AssertRed(condOnly, SkillDefV3Lint.RPassiveEffectsRequired, "passive_effects");
        }

        // ============================================================================================
        // 二、passive_effect_unknown_key / passive_effect_value_invalid（红 L2/L3）：效果值域
        // ============================================================================================

        [Fact]
        public void PassiveEffectUnknownKey_Red_WhenKeyOutside35Whitelist()
        {
            var def = EffectPassive();
            def.PassiveEffects = Dict("dmg_pct", "5");     // 白名单外（正确写法是 damage_pct）
            AssertRed(def, SkillDefV3Lint.RPassiveEffectUnknownKey, "passive_effects");
        }

        [Fact]
        public void PassiveEffectUnknownKey_NoHit_WhenAllKeysKnown()
        {
            var def = EffectPassive();
            def.PassiveEffects = Dict("hp_regen", "2", "stamina_cost_pct", "-4");  // 负值合法
            AssertNone(def, SkillDefV3Lint.RPassiveEffectUnknownKey);
            AssertNone(def, SkillDefV3Lint.RPassiveEffectValueInvalid);
        }

        [Fact]
        public void PassiveEffectValueInvalid_Red_WhenNotNumberOrZero()
        {
            var abc = EffectPassive();
            abc.PassiveEffects = Dict("hp_regen", "abc");
            AssertRed(abc, SkillDefV3Lint.RPassiveEffectValueInvalid, "passive_effects");

            var zero = EffectPassive();
            zero.PassiveEffects = Dict("hp_regen", "0");
            AssertRed(zero, SkillDefV3Lint.RPassiveEffectValueInvalid, "passive_effects");
        }

        [Fact]
        public void PassiveEffectValueInvalid_NoHit_WhenFiniteNonZero()
        {
            AssertNone(EffectPassive(), SkillDefV3Lint.RPassiveEffectValueInvalid);
        }

        // ============================================================================================
        // 三、passive_mode_trigger_mismatch（红 L4）：mode×trigger 组合
        // ============================================================================================

        [Fact]
        public void PassiveModeTriggerMismatch_Red_WhenPairOutsideAllowedTable()
        {
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Aura;
            def.PassiveTrigger = PassiveTrigger.OnHit;      // aura 只允许 ally_aura
            AssertRed(def, SkillDefV3Lint.RPassiveModeTriggerMismatch, "mode");
        }

        // ============================================================================================
        // 四、passive_condition_duplicate_source / unknown_key / value_invalid（红 L5/L6/值域兜底）
        // ============================================================================================

        [Fact]
        public void PassiveConditionDuplicateSource_Red_WhenChanceOrIcdInContainer()
        {
            var chance = EffectPassive();
            chance.PassiveMode = PassiveMode.Conditional;
            chance.PassiveTrigger = PassiveTrigger.HpBelow;
            chance.PassiveCondition = Dict("chance", "50");
            AssertRed(chance, SkillDefV3Lint.RPassiveConditionDuplicateSource, "passive_condition");

            var icd = EffectPassive();
            icd.PassiveMode = PassiveMode.Conditional;
            icd.PassiveTrigger = PassiveTrigger.HpBelow;
            icd.PassiveCondition = Dict("icd", "3");
            AssertRed(icd, SkillDefV3Lint.RPassiveConditionDuplicateSource, "passive_condition");
        }

        [Fact]
        public void PassiveConditionUnknownKey_Red_WhenKeyOutsideConditionDomain()
        {
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Conditional;
            def.PassiveTrigger = PassiveTrigger.HpBelow;
            def.PassiveCondition = Dict("bogus", "1");
            AssertRed(def, SkillDefV3Lint.RPassiveConditionUnknownKey, "passive_condition");
        }

        [Fact]
        public void PassiveConditionValueInvalid_Red_WhenTriggerNoneOrRangeViolation()
        {
            // trigger=none（常驻）不收条件
            var onNone = EffectPassive();
            onNone.PassiveCondition = Dict("hp_pct", "40");
            AssertRed(onNone, SkillDefV3Lint.RPassiveConditionValueInvalid, "passive_condition");

            // hp_pct 超出 0..100
            var outOfRange = EffectPassive();
            outOfRange.PassiveMode = PassiveMode.Conditional;
            outOfRange.PassiveTrigger = PassiveTrigger.HpBelow;
            outOfRange.PassiveCondition = Dict("hp_pct", "140");
            AssertRed(outOfRange, SkillDefV3Lint.RPassiveConditionValueInvalid, "passive_condition");
        }

        [Fact]
        public void PassiveConditionRed_NoHit_WhenValid()
        {
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Conditional;
            def.PassiveTrigger = PassiveTrigger.HpBelow;
            def.PassiveCondition = Dict("hp_pct", "40");
            AssertNone(def, SkillDefV3Lint.RPassiveConditionDuplicateSource);
            AssertNone(def, SkillDefV3Lint.RPassiveConditionUnknownKey);
            AssertNone(def, SkillDefV3Lint.RPassiveConditionValueInvalid);
        }

        // ============================================================================================
        // 五、scope_tag_unknown（红 L7）：18 词表外死标签
        // ============================================================================================

        [Fact]
        public void ScopeTagUnknown_Red_WhenOutside18Tags()
        {
            var def = EffectPassive();
            def.PassiveEffects = Dict("damage_pct", "6");
            def.ScopeTag = "sword";
            AssertRed(def, SkillDefV3Lint.RScopeTagUnknown, "scope_tag");
        }

        [Fact]
        public void ScopeTagUnknown_NoHit_WhenKnownOrEmpty()
        {
            var known = EffectPassive();
            known.PassiveEffects = Dict("damage_pct", "6");
            known.ScopeTag = "slash";
            AssertNone(known, SkillDefV3Lint.RScopeTagUnknown);
            AssertNone(EffectPassive(), SkillDefV3Lint.RScopeTagUnknown);
        }

        // ============================================================================================
        // 六、passive_def_version_too_low（红，S2 挂账 #4）：容器与 def_version 不匹配
        // ============================================================================================

        [Fact]
        public void PassiveDefVersionTooLow_Red_WhenContainerWithoutVersion2()
        {
            var def = EffectPassive();
            def.DefVersion = 1;
            AssertRed(def, SkillDefV3Lint.RPassiveDefVersionTooLow, "def_version");
        }

        // ============================================================================================
        // 七、passive_effects_on_active（黄 L10）：字段放错
        // ============================================================================================

        [Fact]
        public void PassiveEffectsOnActive_Yellow_WhenActiveCarriesContainer()
        {
            var active = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_active",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试主动",
                PassiveEffects = Dict("hp_regen", "2")
            };
            AssertYellow(active, SkillDefV3Lint.YPassiveEffectsOnActive, "passive_effects");

            var condOnActive = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_active",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试主动",
                PassiveCondition = Dict("hp_pct", "40")
            };
            AssertYellow(condOnActive, SkillDefV3Lint.YPassiveEffectsOnActive, "passive_condition");
        }

        [Fact]
        public void PassiveEffectsOnActive_NoHit_WhenActiveWithoutContainer()
        {
            var active = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_active",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试主动"
            };
            AssertNone(active, SkillDefV3Lint.YPassiveEffectsOnActive);
        }

        // ============================================================================================
        // 八、scope_tag_without_modifier_slot（黄 L9）：标签白写
        // ============================================================================================

        [Fact]
        public void ScopeTagWithoutModifierSlot_Yellow_WhenNoModifierSlotEffect()
        {
            var def = EffectPassive();
            def.ScopeTag = "slash";     // effects 只有 hp_regen ⇒ 修饰器权重恒 0
            AssertYellow(def, SkillDefV3Lint.YScopeTagWithoutModifierSlot, "scope_tag");
        }

        [Fact]
        public void ScopeTagWithoutModifierSlot_NoHit_WhenModifierSlotPresent()
        {
            foreach (string key in new[] { "damage_pct", "attack_pct", "stagger_pct", "knockback_pct" })
            {
                var def = EffectPassive();
                def.PassiveEffects = Dict(key, "6");
                def.ScopeTag = "slash";
                AssertNone(def, SkillDefV3Lint.YScopeTagWithoutModifierSlot);
            }
        }

        // ============================================================================================
        // 九、passive_condition_ignored / passive_condition_key_not_consumed（黄 L8 / §4.3）：条件白写
        // ============================================================================================

        [Fact]
        public void PassiveConditionIgnored_Yellow_WhenKeyNotConsumedByTrigger()
        {
            // 值域先过关（hp_below 必须带 hp_pct），多写一个该 trigger 不消费的 tag ⇒ 黄
            // （a2 纯报废后 radius/duration 归零消费黄码，不再走本码，故样本改用仍消费面存在但只属 on_hit 的 tag）
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Conditional;
            def.PassiveTrigger = PassiveTrigger.HpBelow;
            def.PassiveCondition = Dict("hp_pct", "40", "tag", "slow");
            AssertYellow(def, SkillDefV3Lint.YPassiveConditionIgnored, "passive_condition");
        }

        [Fact]
        public void PassiveConditionIgnored_RedPrecedesYellow_WhenValueDomainFails()
        {
            // 规格 L8 示例（hp_below + radius）实跑会先被值域红拦（hp_pct 必填）⇒ 红先行，黄不叠
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Conditional;
            def.PassiveTrigger = PassiveTrigger.HpBelow;
            def.PassiveCondition = Dict("radius", "10");
            AssertRed(def, SkillDefV3Lint.RPassiveConditionValueInvalid, "passive_condition");
            AssertEmpty(WithCode(SkillDefV3Lint.LintSingle(def), SkillDefV3Lint.YPassiveConditionIgnored));
        }

        [Fact]
        public void PassiveConditionIgnored_NoHit_WhenKeyConsumed()
        {
            var aura = EffectPassive();
            aura.PassiveMode = PassiveMode.Aura;
            aura.PassiveTrigger = PassiveTrigger.AllyAura;
            aura.PassiveCondition = Dict("include_self", "1");
            AssertNone(aura, SkillDefV3Lint.YPassiveConditionIgnored);

            var hp = EffectPassive();
            hp.PassiveMode = PassiveMode.Conditional;
            hp.PassiveTrigger = PassiveTrigger.HpBelow;
            hp.PassiveCondition = Dict("hp_pct", "40");
            AssertNone(hp, SkillDefV3Lint.YPassiveConditionIgnored);
        }

        [Fact]
        public void PassiveConditionKeyNotConsumed_Yellow_WhenZeroConsumedKeys()
        {
            // a2 纯报废（legacy 退役批·R1a）：radius/duration 加入零消费死键集（引擎读点已删）。
            foreach (string key in new[] { "stack", "distance", "radius", "duration" })
            {
                var def = EffectPassive();
                def.PassiveMode = PassiveMode.Event;
                def.PassiveTrigger = PassiveTrigger.OnHit;     // 值域面不强制附加键
                def.PassiveCondition = Dict(key, "2");
                AssertYellow(def, SkillDefV3Lint.YPassiveConditionKeyNotConsumed, "passive_condition");
            }
        }

        [Fact]
        public void PassiveConditionKeyNotConsumed_NoHit_ForOtherKeys()
        {
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Aura;
            def.PassiveTrigger = PassiveTrigger.AllyAura;
            def.PassiveCondition = Dict("include_self", "1");
            AssertNone(def, SkillDefV3Lint.YPassiveConditionKeyNotConsumed);
        }

        // ============================================================================================
        // 十、passive_resist_over_cap（黄 L11）：抗性超上限
        // ============================================================================================

        [Fact]
        public void PassiveEffect_Red_WhenValueExceedsWriteCap()
        {
            // res_all 写侧帽 = 百分比类 100（2026-12-25 F2）；105 在解析层是红（值域帽对称）
            var def = EffectPassive();
            def.PassiveEffects = Dict("res_all_pct", "105");     // W01 上限 60
            AssertRed(def, SkillDefV3Lint.RPassiveEffectValueInvalid, "passive_effects");

            // 负值同帽：stamina_cost_pct 是百分比类 ⇒ 写侧帽 -100
            var neg = EffectPassive();
            neg.PassiveEffects = Dict("stamina_cost_pct", "-105");
            AssertRed(neg, SkillDefV3Lint.RPassiveEffectValueInvalid, "passive_effects");
        }

        [Fact]
        public void PassiveEffect_NoCapRed_AtCapBoundary_AndNegativeAllowed()
        {
            // 帽边界 = 合法（|value| <= 帽；百分比类 100）
            var atCap = EffectPassive();
            atCap.PassiveEffects = Dict("res_all_pct", "100");
            AssertNone(atCap, SkillDefV3Lint.RPassiveEffectValueInvalid);
            var atCapNeg = EffectPassive();
            atCapNeg.PassiveEffects = Dict("stamina_cost_pct", "-100");
            AssertNone(atCapNeg, SkillDefV3Lint.RPassiveEffectValueInvalid);

            // 减益设计（自减伤害）在帽内照收，不是「值域错误」
            var debuff = EffectPassive();
            debuff.PassiveEffects = Dict("damage_pct", "-10");
            AssertNone(debuff, SkillDefV3Lint.RPassiveEffectValueInvalid);
        }

        [Fact]
        public void PassiveResistOverCap_NoHit_WhenUnderCap()
        {
            var under = EffectPassive();
            under.PassiveEffects = Dict("res_all_pct", "8");
            AssertNone(under, SkillDefV3Lint.YPassiveResistOverCap);

            // 防御系武魂上限 70（W11-W13/W18）
            var defenseSoul = EffectPassive();
            defenseSoul.WuhunId = "W18";
            defenseSoul.PassiveEffects = Dict("res_all_pct", "10");
            AssertNone(defenseSoul, SkillDefV3Lint.YPassiveResistOverCap);
        }

        [Fact]
        public void PassiveEffectOverBuiltinMax_YellowCode_IsRetired_AndAboveBuiltinValueIsClean()
        {
            // 2026-12-25 尘拍板撤 L11b：超过内置最大不再出黄（改为三段累进计价）；damage_pct=15 在百分比类帽 100 内
            // ⇒ 既不是红也不是黄；且码名不得以常量/字面量形式回到 lint 源。
            var def = EffectPassive();
            def.PassiveEffects = Dict("damage_pct", "15");
            AssertNone(def, SkillDefV3Lint.RPassiveEffectValueInvalid);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => string.Equals(i.Code, "passive_effect_over_builtin_max", StringComparison.Ordinal));
            string src = SourceLockKit.StripComments(ReadSource("src/Core/SkillDefV3Lint.cs"));
            Assert.DoesNotContain("passive_effect_over_builtin_max", src);
            Assert.DoesNotContain("YPassiveEffectOverBuiltinMax", src);
        }

        [Fact]
        public void PassiveEffectCount_Red_WhenMoreThanThreeRows()
        {
            var def = EffectPassive();
            def.PassiveEffects = Dict("hp_max_pct", "5", "move_speed_pct", "5", "hp_regen", "1", "armor_flat", "2");
            AssertRed(def, SkillDefV3Lint.RPassiveEffectCountExceeded, "passive_effects");

            // 3 行 = 内置最大键数（W15_P01a）= 合法
            var three = EffectPassive();
            three.PassiveEffects = Dict("damage_pct", "4", "stagger_pct", "6", "stamina_cost_pct", "-4");
            AssertNone(three, SkillDefV3Lint.RPassiveEffectCountExceeded);
        }

        // ============================================================================================
        // 十一、passive_chance_unused / passive_chance_zero（黄 L12 / 红，S2 补）：机会率
        // ============================================================================================

        [Fact]
        public void PassiveChanceUnused_Yellow_WhenPathNeverRolls()
        {
            var def = EffectPassive();      // permanent 不掷点
            def.PassiveChance = 0.5f;
            AssertYellow(def, SkillDefV3Lint.YPassiveChanceUnused, "chance");
        }

        [Fact]
        public void PassiveChanceUnused_NoHit_WhenRollingOrFullChance()
        {
            AssertNone(EffectPassive(), SkillDefV3Lint.YPassiveChanceUnused);   // chance=1 缺省

            var evt = EffectPassive();
            evt.PassiveMode = PassiveMode.Event;
            evt.PassiveTrigger = PassiveTrigger.OnHit;
            evt.PassiveChance = 0.5f;   // 事件门会掷点
            AssertNone(evt, SkillDefV3Lint.YPassiveChanceUnused);
        }

        [Fact]
        public void PassiveChanceZero_Red_WhenRollingPathWithZeroChance()
        {
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Event;
            def.PassiveTrigger = PassiveTrigger.OnHit;
            def.PassiveChance = 0f;
            AssertRed(def, SkillDefV3Lint.RPassiveChanceZero, "chance");
        }

        [Fact]
        public void PassiveChanceZero_NoHit_WhenNonZeroOrNonRolling()
        {
            var evt = EffectPassive();
            evt.PassiveMode = PassiveMode.Event;
            evt.PassiveTrigger = PassiveTrigger.OnHit;
            evt.PassiveChance = 0.25f;
            AssertNone(evt, SkillDefV3Lint.RPassiveChanceZero);

            // permanent + chance=0 ⇒ 归「白给」黄，不叠「永不触发」红
            var perm = EffectPassive();
            perm.PassiveChance = 0f;
            AssertNone(perm, SkillDefV3Lint.RPassiveChanceZero);
            AssertYellow(perm, SkillDefV3Lint.YPassiveChanceUnused, "chance");
        }

        // ============================================================================================
        // 十二、passive_icd_trigger_unsupported（黄，S2 补）：状态型 trigger 写顶层 icd
        // ============================================================================================

        [Fact]
        public void PassiveIcdTriggerUnsupported_Yellow_WhenStateTriggerWithTopLevelIcd()
        {
            var def = EffectPassive();
            def.PassiveMode = PassiveMode.Conditional;
            def.PassiveTrigger = PassiveTrigger.HpBelow;
            def.PassiveIcd = 5f;
            AssertYellow(def, SkillDefV3Lint.YPassiveIcdTriggerUnsupported, "icd");
        }

        [Fact]
        public void PassiveIcdTriggerUnsupported_NoHit_WhenEventTriggerOrZeroIcd()
        {
            var evt = EffectPassive();
            evt.PassiveMode = PassiveMode.Event;
            evt.PassiveTrigger = PassiveTrigger.OnHit;
            evt.PassiveIcd = 5f;    // 离散事件触发器吃 icd
            AssertNone(evt, SkillDefV3Lint.YPassiveIcdTriggerUnsupported);

            var zero = EffectPassive();
            zero.PassiveMode = PassiveMode.Conditional;
            zero.PassiveTrigger = PassiveTrigger.HpBelow;
            zero.PassiveIcd = 0f;
            AssertNone(zero, SkillDefV3Lint.YPassiveIcdTriggerUnsupported);
        }

        // ============================================================================================
        // 十三、闸门与噪声预算
        // ============================================================================================

        [Fact]
        public void DisabledDef_NoPassiveContainerCodes()
        {
            var def = EffectPassive();
            def.Enabled = false;
            def.PassiveEffects = Dict("dmg_pct", "5");      // 值域也不判（死配置不冤枉人）
            def.ScopeTag = "sword";
            def.DefVersion = 1;
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
            Assert.Empty(WithCode(report, SkillDefV3Lint.RPassiveEffectUnknownKey));
            Assert.Empty(WithCode(report, SkillDefV3Lint.RScopeTagUnknown));
            Assert.Empty(WithCode(report, SkillDefV3Lint.RPassiveDefVersionTooLow));
            Assert.Empty(WithCode(report, SkillDefV3Lint.RPassiveEffectsRequired));
        }

        [Fact]
        public void ActiveDefWithContainer_OnlyFieldMisplacedYellow_NoValueDomainNoise()
        {
            var active = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_active",
                WuhunId = "W01",
                School = "强攻",
                Name = "测试主动",
                PassiveEffects = Dict("dmg_pct", "5"),     // 值域坏 + 字段放错 ⇒ 只出放错黄
                ScopeTag = "sword"
            };
            SkillDefLintReport report = SkillDefV3Lint.LintSingle(active);
            Assert.Single(WithCode(report, SkillDefV3Lint.YPassiveEffectsOnActive));
            Assert.Empty(WithCode(report, SkillDefV3Lint.RPassiveEffectUnknownKey));
            Assert.Empty(WithCode(report, SkillDefV3Lint.RScopeTagUnknown));
        }

        // ============================================================================================
        // 十四、判据单源锁：lint 源码禁写第二份白名单 / 值域表（passive-pool-spec §4.6）
        // ============================================================================================

        [Fact]
        public void LintSource_HasNoSecondCopyOfPassiveWhitelists()
        {
            string src = ReadSource("src/Core/SkillDefV3Lint.cs");
            // 效果/条件白名单与值域判据只能经 PassiveDefParamRules 单源进入 lint：词表名/解析函数不得以裸字面出现
            Assert.Equal(0, CountOccurrences(src, "EffectKeys"));
            Assert.Equal(0, CountOccurrences(src, "SkillParamRules.ConditionKeys"));
            Assert.Equal(0, CountOccurrences(src, "TryParseEffects"));
            Assert.Equal(0, CountOccurrences(src, "TryParseCondition"));
            // mode×trigger 组合表禁自写一份（自写 = switch(mode) 分发；lint 只能调 IsPassiveTriggerAllowed 单源谓词，
            // DescribeAllowedTriggers 仅用于报错文案的允许清单）
            Assert.Equal(0, CountOccurrences(src, "case PassiveMode"));
            Assert.True(CountOccurrences(src, "IsPassiveTriggerAllowed") >= 1, "lint 必须委托组合表单源谓词");
            // 四个 Try 判据必须经单源函数进入（引用次数 ≥ 4：效果/条件/标签/def_version 各一处调用点）
            Assert.True(CountOccurrences(src, "PassiveDefParamRules.TryValidate") >= 4,
                "SkillDefV3Lint 必须经 PassiveDefParamRules.TryValidate* 单源判据");
            // 批 1（被动平衡重设计）：写侧帽与键数上限同样只能来自单源 —— lint 内禁手写第二份帽值表。
            // 2026-12-25 撤 L11b（超过内置最大的黄码）后，lint 不再反推帽/内置最大（原 TryGetDeclaredCapBase 调用点删除）；
            // 改为钉：槽位分类/上限仍经 PassiveSlotKeys 单源（IsResistSlot），键数上限经 MaxPassiveEffects。
            Assert.True(CountOccurrences(src, "PassiveSlotKeys.IsResistSlot") >= 1,
                "lint 的抗性上限黄必须引 PassiveSlotKeys 槽位单源");
            Assert.True(CountOccurrences(src, "SkillParamRules.MaxPassiveEffects") >= 1,
                "lint 的键数红码必须引 SkillParamRules.MaxPassiveEffects 单源常量");
        }

        // ============================================================================================
        // 十五、504 行零误伤锁（passive-pool-spec §4.6）：红 = 0；passive_* 前缀黄 = 0
        // ============================================================================================

        [Fact]
        public void Baseline504PassiveCsv_LintZeroRed_ZeroPassivePrefixYellow()
        {
            string csv = ReadDataText("passive_skill_defs.csv");
            var errors = new List<string>();
            List<PassiveSkillRowV2> rows = SkillCsvV2Parser.ParsePassiveCsv(csv, "passive_skill_defs.csv", errors);
            Assert.Empty(errors);
            Assert.Equal(504, rows.Count);

            // 白名单登记：passive_* 前缀的 6 个黄码（五码 L8/L10/L11/L12/key_not_consumed + S2 的 icd 码）必须零命中；
            // scope_tag_without_modifier_slot（无前缀）与库级既有黄允许命中，随本波登记。
            var forbiddenYellow = new HashSet<string>(StringComparer.Ordinal)
            {
                SkillDefV3Lint.YPassiveEffectsOnActive,
                SkillDefV3Lint.YPassiveConditionIgnored,
                SkillDefV3Lint.YPassiveConditionKeyNotConsumed,
                SkillDefV3Lint.YPassiveResistOverCap,
                SkillDefV3Lint.YPassiveChanceUnused,
                SkillDefV3Lint.YPassiveIcdTriggerUnsupported
            };

            int redCount = 0;
            int forbiddenYellowCount = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                SkillDefV3 def = ToV3(rows[i]);
                SkillDefLintReport report = SkillDefV3Lint.LintSingle(def);
                redCount += report.RedCount;
                for (int j = 0; j < report.Issues.Count; j++)
                {
                    SkillDefLintIssue issue = report.Issues[j];
                    if (issue.Severity == SkillDefLintSeverity.Yellow && forbiddenYellow.Contains(issue.Code))
                    {
                        forbiddenYellowCount++;
                    }
                }
            }
            Assert.Equal(0, redCount);
            Assert.Equal(0, forbiddenYellowCount);
        }

        /// <summary>CSV 行 → V3（迁移口径：三键入容器、chance/icd 顶层化、def_version=2；passive-pool-spec §4.6 的测试用转换）。</summary>
        private static SkillDefV3 ToV3(PassiveSkillRowV2 row)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = row.SkillId ?? "",
                WuhunId = row.WuhunId ?? "",
                Slot = row.Slot,
                Name = row.NameBase ?? "",
                DisplayDesc = row.DisplayDesc ?? "",
                PassiveMode = row.Mode,
                PassiveTrigger = row.Trigger,
                SpecialHandler = row.SpecialHandler,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveEffects = ToDict(row.Effects),
                ScopeTag = row.ScopeTag ?? ""
            };
            var cond = ToDict(row.Condition);
            string raw;
            float value;
            if (cond.TryGetValue(SkillParamRules.ChanceKey, out raw)
                && SkillParamSyntax.TryParseNumber(raw, out value))
            {
                def.PassiveChance = Math.Max(0f, Math.Min(1f, value / 100f));   // CSV 条件列 chance 是 0..100 百分比
                cond.Remove(SkillParamRules.ChanceKey);
            }
            if (cond.TryGetValue(SkillParamRules.IcdKey, out raw)
                && SkillParamSyntax.TryParseNumber(raw, out value))
            {
                def.PassiveIcd = value;
                cond.Remove(SkillParamRules.IcdKey);
            }
            def.PassiveCondition = cond;
            return def;
        }

        /// <summary>SkillParamMap → 键值字典（与 <see cref="PassiveDefRows"/> 同口径的测试用转换；ToParamMap 的单源只单向）。</summary>
        private static Dictionary<string, string> ToDict(SkillParamMap map)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (map == null || map.IsEmpty) return d;
            foreach (string key in map.Keys)
            {
                d[key] = map.GetRaw(key) ?? "";
            }
            return d;
        }

        // ============================================================================================
        // 辅助（数据/源码读取）
        // ============================================================================================

        private static int CountOccurrences(string text, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir, ".."));
        }
    }

    /// <summary>
    /// S3 十七码的本地化面：34 个键（msg + hint）必须中英成对、非空、不同串、占位符个数一致，
    /// 且都被 `SkillDefV3Lint` 引用（声明了没人用 = 死键 = 假覆盖）。
    /// 翻 <see cref="L.UseEnglish"/> ⇒ 单放 StaticRuntimeState 串行域。
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassivePoolLintLocalizationTests : IDisposable
    {
        private readonly bool _origEnglish;

        public PassivePoolLintLocalizationTests()
        {
            _origEnglish = L.UseEnglish;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        private static readonly string[] Keys =
        {
            "forge_passive_effects_required", "forge_passive_effects_required_hint",
            "forge_passive_effect_unknown_key", "forge_passive_effect_unknown_key_hint",
            "forge_passive_effect_value_invalid", "forge_passive_effect_value_invalid_hint",
            "forge_passive_mode_trigger_mismatch", "forge_passive_mode_trigger_mismatch_hint",
            "forge_passive_condition_duplicate_source", "forge_passive_condition_duplicate_source_hint",
            "forge_passive_condition_unknown_key", "forge_passive_condition_unknown_key_hint",
            "forge_passive_condition_value_invalid", "forge_passive_condition_value_invalid_hint",
            "forge_scope_tag_unknown", "forge_scope_tag_unknown_hint",
            "forge_passive_def_version_too_low", "forge_passive_def_version_too_low_hint",
            "forge_passive_effects_on_active", "forge_passive_effects_on_active_hint",
            "forge_scope_tag_without_modifier_slot", "forge_scope_tag_without_modifier_slot_hint",
            "forge_passive_condition_ignored", "forge_passive_condition_ignored_hint",
            "forge_passive_condition_key_not_consumed", "forge_passive_condition_key_not_consumed_hint",
            "forge_passive_resist_over_cap", "forge_passive_resist_over_cap_hint",
            "forge_passive_chance_unused", "forge_passive_chance_unused_hint",
            "forge_passive_chance_zero", "forge_passive_chance_zero_hint",
            "forge_passive_icd_trigger_unsupported", "forge_passive_icd_trigger_unsupported_hint"
        };

        private static int CountPlaceholder(string text)
        {
            int n = 0;
            for (int i = 0; i + 1 < (text ?? "").Length; i++)
            {
                if (text[i] == '{' && text[i + 1] >= '0' && text[i + 1] <= '9') n++;
            }
            return n;
        }

        [Fact]
        public void EveryKey_IsPaired_AndPlaceholderCountsMatch()
        {
            L.UseEnglish = false;
            var zh = new string[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
            {
                zh[i] = L.T(Keys[i]);
                Assert.NotEqual(Keys[i], zh[i]);        // 缺键会回落键名本身
                Assert.False(string.IsNullOrWhiteSpace(zh[i]));
            }

            L.UseEnglish = true;
            for (int i = 0; i < Keys.Length; i++)
            {
                string en = L.T(Keys[i]);
                Assert.NotEqual(Keys[i], en);
                Assert.False(string.IsNullOrWhiteSpace(en));
                Assert.NotEqual(zh[i], en);             // 真译文，不是中英同文
                Assert.Equal(CountPlaceholder(zh[i]), CountPlaceholder(en));
            }
        }

        [Fact]
        public void EveryKey_IsReferencedByLintSource()
        {
            string src = ReadSource("src/Core/SkillDefV3Lint.cs");
            for (int i = 0; i < Keys.Length; i++)
            {
                Assert.True(src.IndexOf("\"" + Keys[i] + "\"", StringComparison.Ordinal) >= 0,
                    "死键（lint 源码未引用）：" + Keys[i]);
            }
        }

        [Fact]
        public void FormattedMessages_RenderWithoutThrowing()
        {
            // 每条按**真实实参个数**渲染一遍：L.F 的 string.Format 失败会被 catch 吞掉并回落成裸键名文本，
            // 所以「占位符个数对、实参给错」这种错只能靠行为锁抓。
            L.UseEnglish = false;
            var messages = new[]
            {
                L.F("forge_passive_effects_required", "dd_p"),
                L.F("forge_passive_effect_unknown_key", "dd_p", "槽位错"),
                L.F("forge_passive_effect_value_invalid", "dd_p", "值错"),
                L.F("forge_passive_mode_trigger_mismatch", "dd_p", "aura", "on_hit", "ally_aura"),
                L.F("forge_passive_condition_duplicate_source", "dd_p", "重复源"),
                L.F("forge_passive_condition_unknown_key", "dd_p", "未知键"),
                L.F("forge_passive_condition_value_invalid", "dd_p", "值域错"),
                L.F("forge_scope_tag_unknown", "死标签"),
                L.F("forge_passive_def_version_too_low", "dd_p", "版本错"),
                L.F("forge_passive_effects_on_active", "dd_a", "passive_effects"),
                L.F("forge_scope_tag_without_modifier_slot", "dd_p", "slash"),
                L.F("forge_passive_condition_ignored", "dd_p", "radius", "hp_below"),
                L.F("forge_passive_condition_key_not_consumed", "dd_p", "stack"),
                L.F("forge_passive_resist_over_cap", "dd_p", "res_all_pct", "80", "60"),
                L.F("forge_passive_chance_unused", "dd_p", "0.5", "permanent"),
                L.F("forge_passive_chance_zero", "dd_p", "0"),
                L.F("forge_passive_icd_trigger_unsupported", "dd_p", "hp_below")
            };
            foreach (string msg in messages)
            {
                Assert.DoesNotContain("{", msg);
                Assert.DoesNotContain("forge_", msg);
            }
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
