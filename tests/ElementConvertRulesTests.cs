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
    /// P0-3（2026-12-08 尘拍板全做）：**武器伤害元素转换** xUnit 契约。
    ///
    /// <para><b>语义靶心（与「附加等值伤害」严格区分）</b>：转换 = 把「原类型总伤」的一部分**搬到**目标元素上，
    /// **净增恒 0**；附伤 = 凭空多一份元素伤害，总伤变大。两者不可互替，所以本文件的第一组用例全是
    /// **守恒真值表**（Σ前 == Σ后），第二组是钳制/脏值，第三组是元素词表，第四组是账本取值口
    /// （按来源组配对 + 取强不叠 + 缺半边不转），第五组是次数核销与「技能伤害不转」的宿主源码锁。</para>
    ///
    /// <para><b>测试边界</b>：tests 只引用 Core ⇒ 宿主补丁（`CombatPatches.PatchCombatAttackScale`）的接线
    /// 一律以**源码锁 + 纯函数真值表**表达（同一支纯函数被宿主唯一调用，源码锁钉住调用点/顺序/门），
    /// 端内实际手感归 W4 回归单。</para>
    /// </summary>
    public sealed class ElementConvertRulesTests
    {
        // ============================================================================================
        // 一、守恒真值表：转换后总伤不变（净增 0），搬走量 == 目标元素增量
        // ============================================================================================

        [Fact]
        public void Convert_PlainPhysical_ThirtyPercentToFrost_KeepsTotal()
        {
            // 题面真值：100 物理 ×30% → 70 物理 + 30 冰霜（总伤 100 不变）
            var dmg = new AttackDamageComponents { Blunt = 100f };
            float moved = ElementConvertRules.Convert(ref dmg, 30f, ElementConvertElement.Frost);

            Assert.Equal(30f, moved, 4);
            Assert.Equal(70f, dmg.Blunt, 4);
            Assert.Equal(30f, dmg.Frost, 4);
            Assert.Equal(100f, dmg.Total, 4);
            // 其余 9 个分量一个都不许动（含 spirit / generic / pickaxe）
            Assert.Equal(0f, dmg.Slash, 4);
            Assert.Equal(0f, dmg.Pierce, 4);
            Assert.Equal(0f, dmg.Chop, 4);
            Assert.Equal(0f, dmg.Pickaxe, 4);
            Assert.Equal(0f, dmg.Generic, 4);
            Assert.Equal(0f, dmg.Fire, 4);
            Assert.Equal(0f, dmg.Lightning, 4);
            Assert.Equal(0f, dmg.Poison, 4);
            Assert.Equal(0f, dmg.Spirit, 4);
        }

        [Fact]
        public void Convert_MixedPhysical_PreservesDistributionOfRemainingTypes()
        {
            // 保分布：非目标分量统一乘 (1-p)，相对比例不变（60/40 → 42/28）
            var dmg = new AttackDamageComponents { Blunt = 60f, Slash = 40f };
            float moved = ElementConvertRules.Convert(ref dmg, 30f, ElementConvertElement.Fire);

            Assert.Equal(30f, moved, 4);
            Assert.Equal(42f, dmg.Blunt, 4);
            Assert.Equal(28f, dmg.Slash, 4);
            Assert.Equal(30f, dmg.Fire, 4);
            Assert.Equal(100f, dmg.Total, 4);
        }

        [Fact]
        public void Convert_TargetAlreadyDominant_OnlyNonTargetPoolIsMoved()
        {
            // 「原类型」= 总伤 − 目标元素分量：已经全是冰的武器再「转冰」⇒ pool 0 ⇒ 一分不动
            var dmg = new AttackDamageComponents { Frost = 80f, Blunt = 20f };
            float moved = ElementConvertRules.Convert(ref dmg, 50f, ElementConvertElement.Frost);

            Assert.Equal(10f, moved, 4);        // pool = 100 − 80 = 20 的一半
            Assert.Equal(10f, dmg.Blunt, 4);
            Assert.Equal(90f, dmg.Frost, 4);
            Assert.Equal(100f, dmg.Total, 4);

            // 纯目标元素武器：一分不转，且不改写任何分量（不是「缩一点再加回同量」那种数值抖动）
            var pure = new AttackDamageComponents { Frost = 55f };
            float movedPure = ElementConvertRules.Convert(ref pure, 35f, ElementConvertElement.Frost);
            Assert.Equal(0f, movedPure, 4);
            Assert.Equal(55f, pure.Frost, 4);
            Assert.Equal(55f, pure.Total, 4);
        }

        [Fact]
        public void Convert_HundredPercent_MovesEverything()
        {
            var dmg = new AttackDamageComponents { Blunt = 40f, Pierce = 35f, Spirit = 25f };
            float moved = ElementConvertRules.Convert(ref dmg, 100f, ElementConvertElement.Lightning);

            Assert.Equal(100f, moved, 4);
            Assert.Equal(0f, dmg.Blunt, 4);
            Assert.Equal(0f, dmg.Pierce, 4);
            Assert.Equal(0f, dmg.Spirit, 4);
            Assert.Equal(100f, dmg.Lightning, 4);
            Assert.Equal(100f, dmg.Total, 4);
        }

        [Fact]
        public void Convert_AllElevenComponents_TotalIsConserved_ForEveryElementAndPct()
        {
            // 全 11 分量 + 四元素 × 六个百分比档：**总伤逐格守恒**（浮点误差级）。
            // 这一格是「净增非零」变异的主要靶面：任何一次「加一份而不搬一份」都会在这里红。
            float[] pcts = { 0f, 1f, 15f, 35f, 66.6f, 100f };
            var elements = new[]
            {
                ElementConvertElement.Fire, ElementConvertElement.Frost,
                ElementConvertElement.Lightning, ElementConvertElement.Poison
            };
            foreach (ElementConvertElement element in elements)
            {
                foreach (float pct in pcts)
                {
                    var dmg = new AttackDamageComponents
                    {
                        Generic = 3f, Blunt = 11f, Slash = 7f, Pierce = 5f, Chop = 2f, Pickaxe = 1f,
                        Fire = 4f, Frost = 6f, Lightning = 8f, Poison = 9f, Spirit = 13f
                    };
                    float before = dmg.Total;
                    float targetBefore = dmg.TargetOf(element);
                    float moved = ElementConvertRules.Convert(ref dmg, pct, element);

                    Assert.Equal(before, dmg.Total, 3);
                    Assert.Equal(targetBefore + moved, dmg.TargetOf(element), 3);
                    Assert.Equal(moved, MovedFromNonTarget(element, before, targetBefore, pct), 3);
                    Assert.True(moved >= 0f);
                    Assert.True(moved <= before + 1e-3f);
                }
            }
        }

        /// <summary>独立复算「该搬多少」（不用被测代码里的同一支 helper，防自证）。</summary>
        private static float MovedFromNonTarget(ElementConvertElement element, float total, float targetBefore, float pct)
        {
            float pool = total - targetBefore;
            float p = Math.Min(100f, Math.Max(0f, pct));
            return pool * p / 100f;
        }

        // ============================================================================================
        // 二、钳制与脏值：越界不炸、不转、不产生 NaN
        // ============================================================================================

        [Fact]
        public void ClampPct_ClampsAndRejectsDirtyValues()
        {
            Assert.Equal(0f, ElementConvertRules.ClampPct(-1f), 4);
            Assert.Equal(0f, ElementConvertRules.ClampPct(float.NaN), 4);
            Assert.Equal(0f, ElementConvertRules.ClampPct(float.PositiveInfinity), 4);
            Assert.Equal(0f, ElementConvertRules.ClampPct(float.NegativeInfinity), 4);
            Assert.Equal(35f, ElementConvertRules.ClampPct(35f), 4);
            Assert.Equal(100f, ElementConvertRules.ClampPct(150f), 4);
            Assert.Equal(ElementConvertRules.MinPct, 0f, 4);
            Assert.Equal(ElementConvertRules.MaxPct, 100f, 4);
        }

        [Fact]
        public void Convert_DirtyPct_NeverConverts_AndNeverCorruptsComponents()
        {
            var dirty = new[] { float.NaN, float.PositiveInfinity, -20f, 0f };
            foreach (float pct in dirty)
            {
                var dmg = new AttackDamageComponents { Blunt = 100f };
                float moved = ElementConvertRules.Convert(ref dmg, pct, ElementConvertElement.Poison);
                Assert.Equal(0f, moved, 4);
                Assert.Equal(100f, dmg.Blunt, 4);
                Assert.Equal(0f, dmg.Poison, 4);
            }

            // 150% ⇒ 按 100% 处理（不是「转 150%」也不是「拒绝」）
            var over = new AttackDamageComponents { Blunt = 100f };
            Assert.Equal(100f, ElementConvertRules.Convert(ref over, 150f, ElementConvertElement.Poison), 4);
            Assert.Equal(0f, over.Blunt, 4);
            Assert.Equal(100f, over.Poison, 4);
        }

        [Fact]
        public void Convert_NoneElement_IsNoOp()
        {
            // 只配了 pct、没配 type ⇒ 不转（宁可不转，绝不替作者猜元素）
            var dmg = new AttackDamageComponents { Blunt = 100f };
            Assert.Equal(0f, ElementConvertRules.Convert(ref dmg, 35f, ElementConvertElement.None), 4);
            Assert.Equal(100f, dmg.Blunt, 4);
            Assert.Equal(100f, dmg.Total, 4);
        }

        [Fact]
        public void Convert_NonPositivePool_IsNoOp()
        {
            // 负伤害（脏数据）/全零：pool ≤ 0 ⇒ 不转（否则会把负数搬成「负元素伤害」）
            var zero = new AttackDamageComponents();
            Assert.Equal(0f, ElementConvertRules.Convert(ref zero, 35f, ElementConvertElement.Fire), 4);
            Assert.Equal(0f, zero.Total, 4);

            var negative = new AttackDamageComponents { Blunt = -5f, Fire = -5f };
            Assert.Equal(0f, ElementConvertRules.Convert(ref negative, 35f, ElementConvertElement.Fire), 4);
            Assert.Equal(-5f, negative.Blunt, 4);
            Assert.Equal(-5f, negative.Fire, 4);
        }

        // ============================================================================================
        // 三、元素词表（fire/frost/lightning/poison，编码 1..4，0 = 不转）
        // ============================================================================================

        [Fact]
        public void Vocabulary_IsClosedSetOfFourElements()
        {
            Assert.Equal(new[] { "fire", "frost", "lightning", "poison" }, ElementConvertRules.ElementNames);

            ElementConvertElement element;
            Assert.True(ElementConvertRules.TryParse("lightning", out element));
            Assert.Equal(ElementConvertElement.Lightning, element);
            Assert.True(ElementConvertRules.TryParse("FROST", out element));   // 大小写不敏感
            Assert.Equal(ElementConvertElement.Frost, element);
            Assert.True(ElementConvertRules.TryParse("  fire ", out element));  // 容忍首尾空白
            Assert.Equal(ElementConvertElement.Fire, element);
            Assert.False(ElementConvertRules.TryParse("holy", out element));
            Assert.Equal(ElementConvertElement.None, element);
            Assert.False(ElementConvertRules.TryParse("", out element));
            Assert.False(ElementConvertRules.TryParse(null, out element));
            // 物理四类与 spirit 不是转换目标（那是「原类型」侧）
            Assert.False(ElementConvertRules.TryParse("slash", out element));
            Assert.False(ElementConvertRules.TryParse("spirit", out element));

            Assert.Equal("frost", ElementConvertRules.ToWire(ElementConvertElement.Frost));
            Assert.Equal("", ElementConvertRules.ToWire(ElementConvertElement.None));
        }

        [Fact]
        public void ElementCode_RoundTrips_AndRejectsOutOfRange()
        {
            var elements = new[]
            {
                ElementConvertElement.Fire, ElementConvertElement.Frost,
                ElementConvertElement.Lightning, ElementConvertElement.Poison
            };
            foreach (ElementConvertElement element in elements)
            {
                int code = ElementConvertRules.ToCode(element);
                Assert.InRange(code, 1, 4);
                Assert.Equal(element, ElementConvertRules.FromCode(code));
                // 编码必须与词表下标一致（词表顺序 = 编码，唯一真源）
                Assert.Equal(ElementConvertRules.ElementNames[code - 1], ElementConvertRules.ToWire(element));
            }
            Assert.Equal(0, ElementConvertRules.ToCode(ElementConvertElement.None));

            // 越界/脏值 ⇒ None（「类型越界就不转」，不猜一个元素）
            var rejected = new[] { 0f, -1f, 5f, 99f, 2.5f, float.NaN, float.PositiveInfinity };
            foreach (float code in rejected)
            {
                Assert.Equal(ElementConvertElement.None, ElementConvertRules.FromCode(code));
            }
        }

        [Fact]
        public void Vocabulary_WireNamesAreTheSameAsSkillBuffVocabulary()
        {
            // 两个词表必须互认：apply_buff 写得出来、账本取得回来
            StatusStat pctStat, typeStat;
            Assert.True(SkillBuffVocabulary.TryParse("damage_convert_pct", out pctStat));
            Assert.Equal(StatusStat.DamageConvertPct, pctStat);
            Assert.True(SkillBuffVocabulary.TryParse("damage_convert_type", out typeStat));
            Assert.Equal(StatusStat.DamageConvertType, typeStat);
            Assert.Equal("damage_convert_pct", SkillBuffVocabulary.ToWire(StatusStat.DamageConvertPct));
            Assert.Equal("damage_convert_type", SkillBuffVocabulary.ToWire(StatusStat.DamageConvertType));
            // 禁与「放大总伤」同键：转换净增 0，damage_pct 净增 > 0
            Assert.NotEqual(StatusStat.DamagePct, pctStat);
        }

        // ============================================================================================
        // 四、「技能伤害不转」的判定口
        // ============================================================================================

        [Fact]
        public void ShouldConvert_SkillDamageNeverConverts()
        {
            Assert.False(ElementConvertRules.ShouldConvert(true, 35f, ElementConvertElement.Frost));
            Assert.False(ElementConvertRules.ShouldConvert(true, 100f, ElementConvertElement.Fire));
            Assert.True(ElementConvertRules.ShouldConvert(false, 35f, ElementConvertElement.Frost));

            // 其余两门前置照旧生效
            Assert.False(ElementConvertRules.ShouldConvert(false, 0f, ElementConvertElement.Frost));
            Assert.False(ElementConvertRules.ShouldConvert(false, float.NaN, ElementConvertElement.Frost));
            Assert.False(ElementConvertRules.ShouldConvert(false, 35f, ElementConvertElement.None));
        }

        // ============================================================================================
        // 五、账本取值口：按「来源组」配对 + 取强不叠 + 缺半边/越界不转 + 到期失效 + 同步扣次
        // ============================================================================================

        private static void PutConversion(StatusLedger ledger, string skillId, float pct, float typeCode, float now,
            float duration = 10f, int charges = 0)
        {
            var pctRequest = new StatusRequest
            {
                SourceKey = "skill:" + skillId + ":damage_convert_pct",
                DisplayName = skillId,
                Stat = StatusStat.DamageConvertPct,
                Value = pct,
                Duration = duration,
                Charges = charges
            };
            ledger.Apply(pctRequest, now);
            var typeRequest = new StatusRequest
            {
                SourceKey = "skill:" + skillId + ":damage_convert_type",
                DisplayName = skillId,
                Stat = StatusStat.DamageConvertType,
                Value = typeCode,
                Duration = duration,
                Charges = charges
            };
            ledger.Apply(typeRequest, now);
        }

        [Fact]
        public void Ledger_ResolvesPairedConversion()
        {
            var ledger = new StatusLedger();
            PutConversion(ledger, "W04_A09a", 35f, ElementConvertRules.ToCode(ElementConvertElement.Frost), 0f);

            float pct;
            ElementConvertElement element;
            Assert.True(ledger.TryResolveElementConversion(1f, out pct, out element));
            Assert.Equal(35f, pct, 3);
            Assert.Equal(ElementConvertElement.Frost, element);
        }

        [Fact]
        public void Ledger_MissingTypeOrInvalidType_DoesNotConvert()
        {
            // ① 只有 pct、没有 type
            var onlyPct = new StatusLedger();
            onlyPct.Apply(new StatusRequest
            {
                SourceKey = "skill:W04_A09a:damage_convert_pct",
                Stat = StatusStat.DamageConvertPct,
                Value = 35f,
                Duration = 10f
            }, 0f);
            float pct;
            ElementConvertElement element;
            Assert.False(onlyPct.TryResolveElementConversion(1f, out pct, out element));
            Assert.Equal(0f, pct, 4);
            Assert.Equal(ElementConvertElement.None, element);

            // ② type 越界（9）/ 非整数（2.5）/ 0
            var badType = new StatusLedger();
            PutConversion(badType, "W04_A09a", 35f, 9f, 0f);
            Assert.False(badType.TryResolveElementConversion(1f, out pct, out element));
            var fractional = new StatusLedger();
            PutConversion(fractional, "W04_A09a", 35f, 2.5f, 0f);
            Assert.False(fractional.TryResolveElementConversion(1f, out pct, out element));
            var zeroCode = new StatusLedger();
            PutConversion(zeroCode, "W04_A09a", 35f, 0f, 0f);
            Assert.False(zeroCode.TryResolveElementConversion(1f, out pct, out element));
        }

        [Fact]
        public void Ledger_DifferentSourcesDoNotPairAndStrongestWins()
        {
            // 两条不同来源：type 只有一个 ⇒ 只有配齐的那条可用（不许「借」别的来源的类型）
            var halfBroken = new StatusLedger();
            halfBroken.Apply(new StatusRequest
            {
                SourceKey = "skill:W01_A10a:damage_convert_pct",
                Stat = StatusStat.DamageConvertPct,
                Value = 50f,
                Duration = 10f
            }, 0f);
            PutConversion(halfBroken, "W02_A09a", 20f, ElementConvertRules.ToCode(ElementConvertElement.Fire), 0f);
            float pct;
            ElementConvertElement element;
            Assert.True(halfBroken.TryResolveElementConversion(1f, out pct, out element));
            Assert.Equal(20f, pct, 3);
            Assert.Equal(ElementConvertElement.Fire, element);

            // 两条都配齐：取最强的百分比（**不叠加**：20 + 50 ≠ 70）
            var competing = new StatusLedger();
            PutConversion(competing, "W01_A10a", 20f, ElementConvertRules.ToCode(ElementConvertElement.Frost), 0f);
            PutConversion(competing, "W02_A09a", 50f, ElementConvertRules.ToCode(ElementConvertElement.Fire), 0f);
            Assert.True(competing.TryResolveElementConversion(1f, out pct, out element));
            Assert.Equal(50f, pct, 3);
            Assert.Equal(ElementConvertElement.Fire, element);
        }

        [Fact]
        public void Ledger_ClampsPctAndExpires()
        {
            var ledger = new StatusLedger();
            PutConversion(ledger, "W04_A09c", 150f, ElementConvertRules.ToCode(ElementConvertElement.Fire), 0f, duration: 5f);
            float pct;
            ElementConvertElement element;
            Assert.True(ledger.TryResolveElementConversion(1f, out pct, out element));
            Assert.Equal(100f, pct, 3);
            Assert.Equal(ElementConvertElement.Fire, element);

            // 到期即失效（Tick 自洽：不靠调用方记得清理）
            Assert.False(ledger.TryResolveElementConversion(6f, out pct, out element));
            Assert.Equal(0f, pct, 4);
        }

        [Fact]
        public void Ledger_ChargeBasedConversion_ConsumesBothStatsPerHit()
        {
            var ledger = new StatusLedger();
            PutConversion(ledger, "W01_A10b", 35f, ElementConvertRules.ToCode(ElementConvertElement.Frost),
                0f, duration: 30f, charges: 2);

            float pct;
            ElementConvertElement element;
            Assert.True(ledger.TryResolveElementConversion(1f, out pct, out element));
            Assert.True(ledger.HasActiveCharge(StatusStat.DamageConvertPct, 1f));
            Assert.True(ledger.HasActiveCharge(StatusStat.DamageConvertType, 1f));
            // 两条同挂 OutgoingAttack 维（宿主一次命中同段核销两条，禁只扣一条留孤儿）
            Assert.Equal(SkillChargeTrigger.OutgoingAttack, SkillChargeRules.TriggerOf(StatusStat.DamageConvertPct));
            Assert.Equal(SkillChargeTrigger.OutgoingAttack, SkillChargeRules.TriggerOf(StatusStat.DamageConvertType));

            // 第一次命中：扣一层，仍可用
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamageConvertPct, SkillChargeTrigger.OutgoingAttack, 1f));
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamageConvertType, SkillChargeTrigger.OutgoingAttack, 1f));
            // 次数型条目 EffectiveValue 只吃原值，不吃 Stacks（与 M5 口径一致）
            Assert.True(ledger.TryResolveElementConversion(1f, out pct, out element));
            Assert.Equal(35f, pct, 3);

            // 第二次命中：用尽即移除 ⇒ 不再转换
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamageConvertPct, SkillChargeTrigger.OutgoingAttack, 1f));
            Assert.True(SkillChargeRules.TryConsumeFor(ledger, StatusStat.DamageConvertType, SkillChargeTrigger.OutgoingAttack, 1f));
            Assert.False(ledger.TryResolveElementConversion(1f, out pct, out element));
        }

        [Fact]
        public void Ledger_OrphanTypeEntryAlone_DoesNotConvert()
        {
            // 只扣 pct、把 type 留成孤儿 ⇒ 也必须是「不转换」（这条钉住孤儿态的语义，不允许「有 type 就转 100%」之类）
            var ledger = new StatusLedger();
            PutConversion(ledger, "W01_A10b", 35f, ElementConvertRules.ToCode(ElementConvertElement.Frost),
                0f, duration: 30f, charges: 1);
            ledger.ConsumeCharge(StatusStat.DamageConvertPct, 1f);
            float pct;
            ElementConvertElement element;
            Assert.False(ledger.TryResolveElementConversion(1f, out pct, out element));
        }

        [Fact]
        public void StatusGrid_LabelsConversionEntriesWithinFiveChars()
        {
            var pctEntry = new StatusHudEntry { Stat = StatusStat.DamageConvertPct, Value = 35f };
            var typeEntry = new StatusHudEntry
            {
                Stat = StatusStat.DamageConvertType,
                Value = ElementConvertRules.ToCode(ElementConvertElement.Frost)
            };
            // 2026-12-16 定稿（spec §1）：DamageConvertPct 属百分比属性 ⇒ 补「%」（转35% = 4 字符）；「转冰」类不变
            Assert.Equal("转35%", StatusGridFormatter.LabelFor(pctEntry));
            Assert.Equal("转冰", StatusGridFormatter.LabelFor(typeEntry));
            Assert.True(StatusGridFormatter.LabelFor(pctEntry).Length <= 5);
            Assert.True(StatusGridFormatter.LabelFor(typeEntry).Length <= 4);
            // 非法编码 ⇒ 「转属」（说清「这条不生效」而不是显示一个数字）
            var dirty = new StatusHudEntry { Stat = StatusStat.DamageConvertType, Value = 12f };
            Assert.Equal("转属", StatusGridFormatter.LabelFor(dirty));
        }

        // ============================================================================================
        // 六、宿主接线源码锁（tests 不引用宿主工程 ⇒ 用源码文本钉住「唯一消费点 / 顺序 / 两道门」）
        // ============================================================================================

        [Fact]
        public void Host_ConversionIsAppliedOnlyInAttackPrefix_BeforeTypeSelectiveMultipliers()
        {
            string combat = ReadSource("src", "CombatPatches.cs");
            // 唯一取值口 + 唯一适用点：全文件各 1 处
            Assert.Equal(1, CountOf(combat, "TryResolveElementConversion("));
            Assert.Equal(1, CountOf(combat, "ElementConvertRules.ShouldConvert("));
            Assert.Equal(1, CountOf(combat, "ApplyElementConversion(hit"));
            Assert.Equal(1, CountOf(combat, "ElementConvertRules.Convert("));   // 只可能在 ApplyElementConversion 内
            // 技能伤害门：判定必须把 SkillHitScope.IsActive 交给 ShouldConvert（禁内联布尔、禁漏门）
            Assert.Equal(1, CountOf(combat, "ElementConvertRules.ShouldConvert(SkillHitScope.IsActive,"));

            // 顺序锁：转换必须排在任何「按类型选择」的处理之前（元素魂骨追加 / 物理四件破甲乘区）
            int convertAt = combat.IndexOf("ApplyElementConversion(hit", StringComparison.Ordinal);
            int boneFireAt = combat.IndexOf("soulAtk.BoneFireFlat > 0f", StringComparison.Ordinal);
            int physVulnAt = combat.IndexOf("ScaleHitPhysical(hit, ArmorBreakRules.ComponentMultiplier(physVuln))",
                StringComparison.Ordinal);
            int attackScaleAt = combat.IndexOf("ScaleHit(hit, mul);", StringComparison.Ordinal);
            Assert.True(convertAt > 0 && boneFireAt > 0 && physVulnAt > 0 && attackScaleAt > 0, "源码锚点未命中");
            Assert.True(attackScaleAt < convertAt, "转换必须在总伤乘区之后（可读性契约）");
            Assert.True(convertAt < boneFireAt, "转换必须在元素魂骨追加之前（否则转换池会连魂骨定值一起搬走一部分）");
            // 魂骨元素词条＝百分比放大 + 定值追加两者都要（2026-12-29 尘二次拍板，取代同日的「仅定值追加」口径）：
            // 四条都必须先 *= 1f + Mathf.Min(2f, Bone*Flat / 100f) 放大已有该元素伤害、再 += 定值；
            // 「只放大不追加」与「只追加不放大」任一单边形态都不得回潮（正面锁 + 顺序锁，按新拍板同步、不是放宽）。
            Assert.Contains("hit.m_damage.m_fire *= 1f + Mathf.Min(2f, soulAtk.BoneFireFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_fire += soulAtk.BoneFireFlat;", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_frost *= 1f + Mathf.Min(2f, soulAtk.BoneFrostFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_frost += soulAtk.BoneFrostFlat;", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_lightning *= 1f + Mathf.Min(2f, soulAtk.BoneLightningFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_lightning += soulAtk.BoneLightningFlat;", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_poison *= 1f + Mathf.Min(2f, soulAtk.BonePoisonFlat / 100f);", combat, StringComparison.Ordinal);
            Assert.Contains("hit.m_damage.m_poison += soulAtk.BonePoisonFlat;", combat, StringComparison.Ordinal);
            int fireMulAt = combat.IndexOf("hit.m_damage.m_fire *= 1f", StringComparison.Ordinal);
            int fireAddAt = combat.IndexOf("hit.m_damage.m_fire += soulAtk.BoneFireFlat;", StringComparison.Ordinal);
            Assert.True(fireMulAt > 0 && fireAddAt > fireMulAt, "必须先百分比放大再追加定值（顺序反了会连定值一起被放大）");
            Assert.True(convertAt < physVulnAt, "转换必须在破甲物理乘区之前（否则搬走的伤害还被当物理加成）");

            // 次数核销必须在转换之后（本发先吃转换、再扣次）
            int consumeAt = combat.IndexOf("TryConsumeFor(soulAtk.Ledger, StatusStat.DamageConvertPct", StringComparison.Ordinal);
            Assert.True(consumeAt > convertAt, "次数核销必须排在转换之后（否则最后一发白扣）");
            Assert.Equal(1, CountOf(combat, "TryConsumeFor(soulAtk.Ledger, StatusStat.DamageConvertType"));
        }

        [Fact]
        public void Host_ConversionCarriesNoPlanetSideEffect()
        {
            // 零新 RPC / 零新 ZDO / 零落盘：转换全在「施法者本机账本 + 本次 HitData」里完成，
            // 联机沿用既有 buff 同步通道（apply_buff 落账本 → 账本随武魂状态同步），本片不新增任何网络键。
            string core = ReadSource("src", "Core", "ElementConvertRules.cs");
            foreach (string forbidden in new[]
            {
                "ZRoutedRpc", "ZDO", "ZNetScene", "ZNetView", "RPC_", "Save(", "File.", "Network"
            })
            {
                Assert.Equal(0, CountOf(core, forbidden));
            }
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, at = 0;
            while (true)
            {
                at = text.IndexOf(needle, at, StringComparison.Ordinal);
                if (at < 0) return count;
                count++;
                at += needle.Length;
            }
        }

        private static string ReadSource(params string[] parts)
        {
            string path = RepoRoot();
            foreach (string part in parts) path = Path.Combine(path, part);
            Assert.True(File.Exists(path), "找不到源码：" + path);
            return File.ReadAllText(path, Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
