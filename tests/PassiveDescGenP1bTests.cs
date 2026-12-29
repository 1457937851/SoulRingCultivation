using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动层描述生成器批 · P1b：11 trigger 句式（trigger 唯一决定句式）+ scope_tag 通道分派（C1 核心）。
    ///
    /// <para>句式口径来自规格 §5.1/§5.2/§6；通道口径**镜像引擎** <c>PassiveEngine.EvaluateScopeModifier</c>
    /// （不照抄现役预览的 else-if 单通道——那样 aoe/control/削韧会漏渲）。</para>
    /// <para>放 StaticRuntimeState 集合：scope 句用 <c>SkillTableRules.ScopeLabel</c>（L.T 双语），本类锁定中文模式。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveDescGenP1bTests : IDisposable
    {
        private readonly bool _origEnglish;

        public PassiveDescGenP1bTests()
        {
            _origEnglish = L.UseEnglish;
            L.UseEnglish = false;
        }

        public void Dispose()
        {
            L.UseEnglish = _origEnglish;
        }

        // ---------------- 夹具 ----------------

        private static SkillDefV3 Passive(
            PassiveTrigger trigger,
            string effects,
            string condition = "",
            string scopeTag = "",
            string wuhun = "W01")
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "T_P01",
                WuhunId = wuhun,
                Name = "测试被动",
                PassiveTrigger = trigger,
                ScopeTag = scopeTag,
            };
            def.PassiveMode = ModeFor(trigger);
            foreach (string pair in effects.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                Assert.True(eq > 0, "effects 形如 k=v;k=v：" + effects);
                def.PassiveEffects[pair.Substring(0, eq)] = pair.Substring(eq + 1);
            }
            foreach (string pair in condition.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                Assert.True(eq > 0, "condition 形如 k=v：" + condition);
                def.PassiveCondition[pair.Substring(0, eq)] = pair.Substring(eq + 1);
            }
            return def;
        }

        // 测试夹具用：与 SkillV2Enums.AllowedTriggers 的完全划分同口径（生产侧派生留 P2）
        private static PassiveMode ModeFor(PassiveTrigger trigger)
        {
            switch (trigger)
            {
                case PassiveTrigger.None: return PassiveMode.Permanent;
                case PassiveTrigger.TrueBodyActive: return PassiveMode.TrueBodyLink;
                case PassiveTrigger.AllyAura: return PassiveMode.Aura;
                case PassiveTrigger.HpBelow:
                case PassiveTrigger.Backstab:
                case PassiveTrigger.OutOfCombat: return PassiveMode.Conditional;
                default: return PassiveMode.Event;
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static IReadOnlyList<SkillDefV3> LoadV4()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            SkillBaselineLoadResult r = SkillBaselineFile.Load(path);
            Assert.True(r.Ok, "v4 内置库载入失败：" + r.Status + " " + r.Error);
            return r.Defs;
        }

        // ============================================================================================
        // 1. 11 个 trigger 句式（trigger 唯一决定）
        // ============================================================================================

        [Fact]
        public void Trigger_None_PermanentPrefix()
        {
            Assert.Equal("常驻效果：生命上限+5%。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "hp_max_pct=5")));
        }

        [Fact]
        public void Trigger_OutOfCombat()
        {
            Assert.Equal("脱战状态下：生命回复+3/秒。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OutOfCombat, "hp_regen=3")));
        }

        [Fact]
        public void Trigger_HpBelow_CarriesThreshold()
        {
            Assert.Equal("生命低于 50% 时：攻击速度+12%。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.HpBelow, "attack_speed_pct=12", "hp_pct=50")));
        }

        // hp_pct 是 hp_below 的必填条件（lint 红）；缺了也不许编造阈值，只说实话。
        [Fact]
        public void Trigger_HpBelow_MissingThreshold_SaysThreshold()
        {
            Assert.Equal("生命低于阈值时：攻击速度+12%。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.HpBelow, "attack_speed_pct=12")));
        }

        [Fact]
        public void Trigger_OnHit()
        {
            // 事件包是时效 buff（缺省 4 秒）：不写时长就暗示常驻 ⇒ 必须渲（R9）
            Assert.Equal("命中时触发：暴击率+5%。效果持续 4 秒。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHit, "crit_chance_pct=5")));
        }

        [Fact]
        public void Trigger_OnHitTaken()
        {
            Assert.Equal("受到攻击时触发：护盾+10点（护盾持续 5 秒）。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHitTaken, "shield_hp=10")));
        }

        // on_kill / on_block / on_dodge 数据零行（P2 开放后可达）：句式先就位，通用时效句 4 秒。
        [Theory]
        [InlineData(PassiveTrigger.OnKill, "击杀时触发：")]
        [InlineData(PassiveTrigger.OnBlock, "格挡时触发：")]
        [InlineData(PassiveTrigger.OnDodge, "闪避时触发：")]
        public void Trigger_EventVariants_ZeroRowButSentenceReady(PassiveTrigger trigger, string prefix)
        {
            string desc = SkillForgeDescription.Generate(Passive(trigger, "damage_pct=5"));
            Assert.StartsWith(prefix, desc, StringComparison.Ordinal);
            Assert.Equal(prefix + "伤害加成+5%。效果持续 4 秒。", desc);
        }

        [Fact]
        public void Trigger_AllyAura_DefaultRadius12_IncludeSelf()
        {
            Assert.Equal("为 12 米内队友（含自身）提供：生命回复+1/秒。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.AllyAura, "hp_regen=1")));
        }

        [Fact]
        public void Trigger_AllyAura_ExplicitRadius_And_ExcludeSelf()
        {
            Assert.Equal("为 20 米内队友（含自身）提供：护甲加成+6%。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.AllyAura, "armor_pct=6", "radius=20")));
            // include_self=0 ⇒ 去掉「（含自身）」
            Assert.Equal("为 20 米内队友提供：护甲加成+6%。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.AllyAura, "armor_pct=6", "radius=20;include_self=0")));
        }

        [Fact]
        public void Trigger_TrueBodyLink_PermanentPartDoubleAndPulseDomain()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.TrueBodyActive, "attack_speed_pct=3;crit_chance_pct=2", "duration=3;radius=10"));
            Assert.Equal("平时常驻 暴击率+2%、攻击速度+3%；真身开启期间同一批加成全额翻倍，以 10 米为界每 3 秒脉冲一次领域。", desc);
        }

        // 真身 duration 缺省 0 = 持续领域（引擎 BuildTrueBodyAura 同口径），禁渲「每 0 秒脉冲」。
        [Fact]
        public void Trigger_TrueBodyLink_NoDuration_SustainedDomain()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.TrueBodyActive, "hp_max_pct=2", "radius=12"));
            Assert.Contains("以 12 米为界持续展开领域。", desc, StringComparison.Ordinal);
            Assert.DoesNotContain("每 0 秒", desc);
        }

        // W22（灵肴鼎）不支持真身联动：引擎整条跳过 ⇒ 只给提示，绝不渲染数值。
        [Fact]
        public void Trigger_TrueBodyLink_W22_Unsupported_NoNumbers()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.TrueBodyActive, "hp_max_pct=2", "radius=12", wuhun: "W22"));
            Assert.Equal("该武魂不支持真身联动，本被动不会生效。", desc);
            Assert.DoesNotContain("+2%", desc);
        }

        // ============================================================================================
        // 2. scope_tag 通道分派（C1 核心：镜像引擎 EvaluateScopeModifier 全通道）
        // ============================================================================================

        // aoe 标签 ⇒ 全部重量进「范围」通道，且修饰槽从常驻列表剔除（否则同一行算两遍）。
        [Fact]
        public void Scope_Aoe_GoesToRadiusChannel_AndLeavesList()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "damage_pct=5", scopeTag: "aoe"));
            Assert.Equal("使用范围系魂技时：范围+5%。", desc);
            Assert.DoesNotContain("伤害加成", desc);
        }

        // control 标签 + stagger ⇒ 削韧通道（不是控制时长：引擎把 stagger_pct 单独剥出来进削韧乘区）。
        [Fact]
        public void Scope_ControlWithStagger_GoesToStaggerChannel()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "stagger_pct=5", scopeTag: "control"));
            Assert.Equal("使用控制系魂技时：削韧+5%。", desc);
            Assert.DoesNotContain("控制时长", desc);
        }

        // control 标签 + 非削韧槽 ⇒ 控制时长通道。
        [Fact]
        public void Scope_ControlWithDamage_GoesToControlDurationChannel()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "damage_pct=6", scopeTag: "control"));
            Assert.Equal("使用控制系魂技时：控制时长+6%。", desc);
            Assert.DoesNotContain("伤害+", desc);
        }

        // 非 control 标签但写了击退 ⇒ 余下重量（含 damage）都进控制时长通道（引擎同口径）。
        [Fact]
        public void Scope_KnockbackForcesControlChannel()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "knockback_pct=4", scopeTag: "slash"));
            Assert.Equal("使用斩击系魂技时：控制时长+4%。", desc);
        }

        // 混合槽：削韧单独一通道，余下（伤害）走伤害通道——两通道都要渲（现役预览的 else-if 会漏一半）。
        [Fact]
        public void Scope_StaggerPlusDamage_RendersBothChannels()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.None, "stagger_pct=3;damage_pct=5", scopeTag: "slash"));
            Assert.Equal("使用斩击系魂技时：削韧+3%、伤害+5%。", desc);
        }

        [Fact]
        public void Scope_DamageOnly_DamageChannel()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "damage_pct=6", scopeTag: "slash"));
            Assert.Equal("使用斩击系魂技时：伤害+6%。", desc);
        }

        // attack_pct 与 damage_pct 同槽相加（引擎 Accumulate 同一 slot）：6+4 = 10。
        [Fact]
        public void Scope_AttackPctAndDamagePct_ShareSlotWeight()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.None, "damage_pct=6;attack_pct=4", scopeTag: "slash"));
            Assert.Equal("使用斩击系魂技时：伤害+10%。", desc);
        }

        // all 标签的中文是「全系」——不再叠一个「系」字。
        [Fact]
        public void Scope_AllTag_NoDoubleClassifier()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "damage_pct=6", scopeTag: "all"));
            Assert.Equal("使用全系魂技时：伤害+6%。", desc);
            Assert.DoesNotContain("全系系", desc);
        }

        // 非修饰槽效果照常按 trigger 渲染；scope 句独立成句接在后面。
        [Fact]
        public void Scope_NonModifierEffects_StayInList()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.None, "damage_pct=5;stamina_cost_pct=-3", scopeTag: "slash"));
            Assert.Equal("常驻效果：体力消耗-3%。使用斩击系魂技时：伤害+5%。", desc);
        }

        // 权重 0（只写标签、四键全缺）⇒ 整个 scope 不渲染（lint 黄 scope_tag_without_modifier_slot）。
        [Fact]
        public void Scope_NoModifierSlot_NotRendered()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.None, "hp_max_pct=5", scopeTag: "slash"));
            Assert.Equal("常驻效果：生命上限+5%。", desc);
            Assert.DoesNotContain("魂技时", desc);
        }

        // 真身句同样剔除修饰槽，且 scope 权重在真身期**不翻倍**（amplify 恒 1）。
        [Fact]
        public void Scope_TrueBody_ExcludesModifierFromListAndNeverDoubles()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.TrueBodyActive, "damage_pct=6;hp_max_pct=2", "duration=3;radius=10", "slash"));
            Assert.Contains("平时常驻 生命上限+2%；", desc, StringComparison.Ordinal);
            Assert.DoesNotContain("平时常驻 生命上限+2%、伤害加成", desc);
            Assert.Contains("使用斩击系魂技时：伤害+6%。", desc, StringComparison.Ordinal);
            Assert.DoesNotContain("伤害+12%", desc);
        }

        // ============================================================================================
        // 4. 跨 trigger 语义改写（禁假话）：反伤 / 回魂点数 / 对敌减速
        // ============================================================================================

        // damage_pct@on_hit_taken 引擎出口改写成 ReflectPct（不掷概率、只反近战）⇒ 不许渲成「伤害加成」。
        [Fact]
        public void OnHitTaken_DamagePct_IsReflect_NotDamageBonus()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHitTaken, "damage_pct=8"));
            Assert.Equal("受到攻击时触发：反射 8% 伤害（仅近战）。", desc);
            Assert.DoesNotContain("伤害加成", desc);
        }

        // attack_pct 与 damage_pct 同槽相加后一起成反伤（引擎 Effects.DamagePct 是两键之和）。
        [Fact]
        public void OnHitTaken_AttackPct_AlsoFoldsIntoReflect()
        {
            Assert.Equal("受到攻击时触发：反射 10% 伤害（仅近战）。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHitTaken, "damage_pct=6;attack_pct=4")));
        }

        // spirit_regen@on_hit 引擎改写成「每次命中回 N 点」（直加、不落账、非 /秒）⇒ 不许带 /秒，也不算时效项。
        [Fact]
        public void OnHit_SpiritRegen_IsPointsPerHit_NotPerSecond()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHit, "spirit_regen=2"));
            Assert.Equal("命中时触发：每次命中回复 2 点魂力。", desc);
            Assert.DoesNotContain("/秒", desc);
            Assert.DoesNotContain("效果持续", desc);
        }

        [Fact]
        public void OnHit_SpiritRegenWithBuff_KeepsTimedNoteForBuffOnly()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHit, "spirit_regen=2;crit_chance_pct=5"));
            Assert.Equal("命中时触发：每次命中回复 2 点魂力、暴击率+5%。效果持续 4 秒。", desc);
        }

        // hit_slow_pct 只在 on_hit 有引擎消费：其他 trigger 一律不渲（引擎零消费，渲了就是「常驻减速」假话）。
        [Fact]
        public void HitSlow_OnNonOnHitTrigger_IsNotRendered()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.None, "hit_slow_pct=10;damage_pct=5"));
            Assert.Equal("常驻效果：伤害加成+5%。", desc);
            Assert.DoesNotContain("命中减速", desc);
            Assert.DoesNotContain("移动速度", desc);
        }

        [Fact]
        public void HitSlow_OnHit_ExplicitDuration_Wins()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.OnHit, "hit_slow_pct=8", "duration=6"));
            Assert.Equal("命中时触发：使目标移动速度-8%（持续 6 秒）。", desc);
        }

        // 没写 hit_slow_pct 但 condition.tag=slow ⇒ 引擎用 35% 缺省档（不是 0 也不是常量 100）。
        [Fact]
        public void TagSlow_OnHit_UsesDefault35Pct()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.OnHit, "damage_pct=5", "tag=slow"));
            Assert.Contains("使目标移动速度-35%（持续 4 秒）", desc, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 5. duration 三重语义 + 缺省时长（R7/R9/R10）
        // ============================================================================================

        [Fact]
        public void EventDefaults_OnHitTaken_Is5Seconds()
        {
            Assert.Equal("受到攻击时触发：暴击率+5%。效果持续 5 秒。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHitTaken, "crit_chance_pct=5")));
        }

        [Fact]
        public void EventDuration_ExplicitValue_Wins()
        {
            Assert.Equal("命中时触发：暴击率+5%。效果持续 3 秒。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHit, "crit_chance_pct=5", "duration=3")));
        }

        // 状态型条件（脱战/hp_below）不是时效包：不得渲「效果持续」（否则暗示只持续几秒）。
        [Fact]
        public void StateTriggers_HaveNoTimedNote()
        {
            Assert.DoesNotContain("效果持续",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OutOfCombat, "hp_regen=2", "duration=5")));
            Assert.DoesNotContain("效果持续",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.HpBelow, "attack_speed_pct=12", "hp_pct=50;duration=5")));
        }

        // 光环的 duration 是**脉冲周期**（实现细节）：按「讲结果不讲实现」不渲时长。
        [Fact]
        public void AllyAura_DurationIsPulsePeriod_NotRenderedAsBuffDuration()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.AllyAura, "hp_regen=1", "radius=12;duration=0.5"));
            Assert.Equal("为 12 米内队友（含自身）提供：生命回复+1/秒。", desc);
            Assert.DoesNotContain("效果持续", desc);
        }

        // ============================================================================================
        // 6. backstab 无 duration 五槽掷骰（R8）
        // ============================================================================================

        // duration<=0 ⇒ 只有 damage/crit_chance/crit_damage/stagger/knockback 五槽当「该次背击掷骰加成」，
        // 其余槽（生命上限/吸血/抗性…）引擎完全不生效 ⇒ 一个都不许渲。
        [Fact]
        public void Backstab_NoDuration_OnlyFiveRollSlots()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.Backstab, "damage_pct=8;crit_chance_pct=10;hp_max_pct=5;lifesteal_pct=3;phys_res_pct=6"));
            Assert.Equal("背击命中时：该次背击 伤害加成+8%、暴击率+10%。", desc);
            Assert.DoesNotContain("生命上限", desc);
            Assert.DoesNotContain("吸血", desc);
            Assert.DoesNotContain("物理抗性", desc);
            Assert.DoesNotContain("效果持续", desc);
        }

        // duration>0 ⇒ 走全槽时效包（这时其余槽真的生效），并标注时长。
        [Fact]
        public void Backstab_WithDuration_AllSlotsTimedBuff()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.Backstab, "damage_pct=8;hp_max_pct=5", "duration=4"));
            Assert.Equal("背击命中时：伤害加成+8%、生命上限+5%。效果持续 4 秒。", desc);
        }

        // ============================================================================================
        // 7. shield_hp 独立通道 + lifesteal 瞬回
        // ============================================================================================

        [Fact]
        public void Shield_OnHit_Default4s()
        {
            Assert.Equal("命中时触发：护盾+10点（护盾持续 4 秒）。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHit, "shield_hp=10")));
        }

        [Fact]
        public void Shield_HpBelow_8s_WithReapplyGate()
        {
            Assert.Equal("生命低于 35% 时：护盾+20点（护盾持续 8 秒，15 秒内不重复上盾）。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.HpBelow, "shield_hp=20", "hp_pct=35")));
        }

        // 背击 duration<=0：ApplyShield 写在 duration>0 分支里 ⇒ 盾**根本不挂**，只有五槽掷骰加成 ⇒ 整句为空
        // （规格 R8 记的「backstab 无 duration 护盾 0.5s」实读证伪：0.5s 下限只在 duration>0 的极小值上生效）。
        [Fact]
        public void Shield_Backstab_NoDuration_ShieldNeverApplied()
        {
            Assert.Equal("", SkillForgeDescription.Generate(Passive(PassiveTrigger.Backstab, "shield_hp=10")));
        }

        // duration 写到 0.2 秒时 DdBuffs.ApplyShield 的 Mathf.Max(0.5f, …) 下限生效：文案必须说 0.5 秒。
        // （盾走独立通道，不计入「效果持续」句，所以只有护盾注记。）
        [Fact]
        public void Shield_TinyDuration_FloorsAtHalfSecond()
        {
            Assert.Equal("背击命中时：护盾+10点（护盾持续 0.5 秒）。",
                SkillForgeDescription.Generate(Passive(PassiveTrigger.Backstab, "shield_hp=10", "duration=0.2")));
        }

        // 吸血：无 duration ⇒ 本次伤害立即回血；显式 duration ⇒ 走账本时效 buff（两者不能同时成立）。
        [Fact]
        public void Lifesteal_OnHit_NoDuration_InstantHeal()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHit, "lifesteal_pct=6"));
            Assert.Equal("命中时触发：吸血+6%（本次伤害立即回复）。", desc);
            Assert.DoesNotContain("效果持续", desc);
        }

        [Fact]
        public void Lifesteal_OnHit_WithDuration_TimedBuff()
        {
            string desc = SkillForgeDescription.Generate(Passive(PassiveTrigger.OnHit, "lifesteal_pct=6", "duration=3"));
            Assert.Equal("命中时触发：吸血+6%。效果持续 3 秒。", desc);
            Assert.DoesNotContain("立即回复", desc);
        }

        // ============================================================================================
        // 8. condition 矩阵：死键不渲 + 错放键不渲 + chance/icd 只在本路径消费时渲
        // ============================================================================================

        // stack / distance 是引擎零消费死键（lint 黄 passive_condition_key_not_consumed）：永不进文案。
        [Fact]
        public void Condition_DeadKeys_NeverRendered()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.HpBelow, "attack_speed_pct=12", "hp_pct=50;stack=2;distance=5"));
            Assert.Equal("生命低于 50% 时：攻击速度+12%。", desc);
            Assert.DoesNotContain("层数", desc);
            Assert.DoesNotContain("距离", desc);
        }

        // 错放的条件键（permanent 上的 radius/duration/include_self/tag）引擎不消费 ⇒ 不许渲（避 condition_ignored 假话）。
        [Fact]
        public void Condition_MisfitKeys_NotRendered()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.None, "hp_max_pct=5", "radius=20;duration=5;include_self=0;tag=slow"));
            Assert.Equal("常驻效果：生命上限+5%。", desc);
            Assert.DoesNotContain("米", desc);
            Assert.DoesNotContain("减速", desc);
        }

        [Fact]
        public void Chance_RenderedOnlyWhenConsumed()
        {
            SkillDefV3 evt = Passive(PassiveTrigger.OnHit, "crit_chance_pct=5");
            evt.PassiveChance = 0.5f;
            Assert.Equal("命中时触发：暴击率+5%。效果持续 4 秒。触发几率 50%。",
                SkillForgeDescription.Generate(evt));

            // 常驻路径不掷点（IsChanceConsumed 假）⇒ 写多少概率都是白给，不渲。
            SkillDefV3 perm = Passive(PassiveTrigger.None, "crit_chance_pct=5");
            perm.PassiveChance = 0.5f;
            Assert.Equal("常驻效果：暴击率+5%。", SkillForgeDescription.Generate(perm));
        }

        [Fact]
        public void Icd_RenderedOnlyWhenConsumed()
        {
            SkillDefV3 evt = Passive(PassiveTrigger.OnHit, "crit_chance_pct=5");
            evt.PassiveIcd = 3f;
            Assert.Equal("命中时触发：暴击率+5%。效果持续 4 秒。内置冷却 3 秒。",
                SkillForgeDescription.Generate(evt));

            SkillDefV3 perm = Passive(PassiveTrigger.None, "crit_chance_pct=5");
            perm.PassiveIcd = 3f;   // SupportsIcd(None) = false ⇒ 引擎不消费
            Assert.Equal("常驻效果：暴击率+5%。", SkillForgeDescription.Generate(perm));
        }

        // 超帽提示在事件列表里同样成立（帽是全被动汇总后削，单行只能提示）。
        [Fact]
        public void OverCapHint_AlsoInsideEventList()
        {
            string desc = SkillForgeDescription.Generate(
                Passive(PassiveTrigger.OnHitTaken, "phys_res_pct=80;shield_hp=10"));
            Assert.Equal("受到攻击时触发：物理抗性+80%（超出上限，实际以封顶为准）、护盾+10点（护盾持续 5 秒）。效果持续 5 秒。", desc);
        }

        // ============================================================================================
        // 3. 内置数据面锁（504 行按引擎口径逐条成立）
        // ============================================================================================

        private const string ScopeSentenceToken = "魂技时：";

        private static readonly string[] ModifierKeys = { "damage_pct", "attack_pct", "stagger_pct", "knockback_pct" };

        private static bool HasModifierSlot(SkillDefV3 def)
        {
            for (int i = 0; i < ModifierKeys.Length; i++)
            {
                if (def.PassiveEffects.ContainsKey(ModifierKeys[i])) return true;
            }
            return false;
        }

        // 76 行 scope+修饰槽：全部渲 scope 句；55 行 true_body 白写（权重 0）：一律不渲。
        [Fact]
        public void Builtin_ScopeChannel_Coverage()
        {
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            int scoped = 0, white = 0, missing = 0, falsePositive = 0;
            int radiusChannel = 0, staggerChannel = 0, damageChannel = 0, controlChannel = 0;
            foreach (SkillDefV3 d in defs)
            {
                if (d.Kind != SkillDefKind.Passive) continue;
                string desc = SkillForgeDescription.Generate(d);
                bool hasTag = !string.IsNullOrEmpty(PassiveScopeTags.Normalize(d.ScopeTag));
                bool hasMod = HasModifierSlot(d);
                if (hasTag && hasMod)
                {
                    scoped++;
                    if (desc.IndexOf(ScopeSentenceToken, StringComparison.Ordinal) < 0) missing++;
                    if (desc.IndexOf("范围+", StringComparison.Ordinal) >= 0) radiusChannel++;
                    if (desc.IndexOf("削韧+", StringComparison.Ordinal) >= 0) staggerChannel++;
                    if (desc.IndexOf("控制时长+", StringComparison.Ordinal) >= 0) controlChannel++;
                    if (desc.IndexOf("伤害+", StringComparison.Ordinal) >= 0) damageChannel++;
                    // 修饰槽不许再出现在「常驻效果」列表里
                    Assert.DoesNotContain("常驻效果：伤害加成", desc);
                }
                if (hasTag && !hasMod)
                {
                    white++;
                    if (desc.IndexOf(ScopeSentenceToken, StringComparison.Ordinal) >= 0) falsePositive++;
                }
                if (!hasTag && desc.IndexOf(ScopeSentenceToken, StringComparison.Ordinal) >= 0) falsePositive++;
            }
            Assert.Equal(76, scoped);          // 规格 §5.2 复算值
            Assert.Equal(55, white);           // 55 行真身白写（权重 0）
            Assert.Equal(0, missing);
            Assert.Equal(0, falsePositive);
            Assert.Equal(1, radiusChannel);    // W05_P02a aoe
            Assert.Equal(9, staggerChannel);   // 原 3 行 + 6 行 scope 亲和换削韧（B10/B14/B28/S03/S05/S06 P09a）
            Assert.Equal(0, controlChannel);   // 数据零行（击退/control+伤害 都可造，见上面的语法级用例）
            Assert.Equal(66, damageChannel);   // 余下 66 行（72 − 6 条 P09a 换削韧；含 1 行 all）
        }

        // 内建 504 行逐行「效果值都出现在文案里」：漏渲会立刻被抓到（规格 §4 数据面不变量）。
        [Fact]
        public void Builtin_EveryEffectValueAppearsInDesc()
        {
            IReadOnlyList<SkillDefV3> defs = LoadV4();
            var missing = new List<string>();
            int passives = 0;
            foreach (SkillDefV3 d in defs)
            {
                if (d.Kind != SkillDefKind.Passive) continue;
                passives++;
                string desc = SkillForgeDescription.Generate(d);
                foreach (KeyValuePair<string, string> kv in d.PassiveEffects)
                {
                    float v;
                    if (!SkillParamSyntax.TryParseNumber(kv.Value, out v)) continue;
                    string text = Math.Abs(v).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                    if (desc.IndexOf(text, StringComparison.Ordinal) < 0)
                    {
                        missing.Add(d.SkillId + ":" + kv.Key + "=" + kv.Value);
                    }
                }
            }
            Assert.Equal(984, passives);
            Assert.True(missing.Count == 0, "效果值未进文案（漏渲）：" + string.Join(",", missing));
        }
    }
}
