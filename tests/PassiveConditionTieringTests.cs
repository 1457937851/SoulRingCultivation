using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// 被动条件细化批（passive-condition-tiering，2026-12-23 尘拍板）锁：
    /// ① 触发折扣真值表（ModeWeight 一族：hp_below 按 hp_pct 分档 30/40/50/50+缺省；include_self=0 光环 0.45；事件五档差异化）；
    /// ② 触发几率系数（只有事件型 5 个 + 背刺乘；其余 5 个不乘）与计价入账（Cost）；
    /// ③ chance 五档下拉（100%/75%/50%/25%/10%；老数据取最近档显示；控件 = Select + 数值界仍 [0,1]）；
    /// ④ include_self（光环也给自己）工坊控件：meta 行 / 五层绑定 / 读写 / 按 trigger=ally_aura 显示；
    /// ⑤ 内置 8 条被动分数下降 + 其余不动 + 最小剩余分不变（10.1882）。
    ///
    /// <para>集合口径：经 <c>PassiveEffectRates.Cost / Rate</c> 现读进程级静态注入点 ⇒ 与 StaticRuntimeState 串行。</para>
    /// </summary>
    [Collection("StaticRuntimeState")]
    public sealed class PassiveConditionTieringTests
    {
        // ============================================================================================
        // ① 触发折扣真值表
        // ============================================================================================

        [Fact]
        public void TriggerWeight_TruthTable_NoCondition()
        {
            Assert.Equal(1.00f, Mode(PassiveMode.Permanent, PassiveTrigger.None, null), 4);
            Assert.Equal(1.00f, Mode(PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive, null), 4);
            Assert.Equal(0.50f, Mode(PassiveMode.Conditional, PassiveTrigger.OutOfCombat, null), 4);
            Assert.Equal(0.35f, Mode(PassiveMode.Conditional, PassiveTrigger.Backstab, null), 4);
            Assert.Equal(0.60f, Mode(PassiveMode.Aura, PassiveTrigger.AllyAura, null), 4);
            Assert.Equal(0.50f, Mode(PassiveMode.Event, PassiveTrigger.OnHit, null), 4);
            Assert.Equal(0.45f, Mode(PassiveMode.Event, PassiveTrigger.OnHitTaken, null), 4);
            Assert.Equal(0.40f, Mode(PassiveMode.Event, PassiveTrigger.OnKill, null), 4);
            Assert.Equal(0.35f, Mode(PassiveMode.Event, PassiveTrigger.OnBlock, null), 4);
            Assert.Equal(0.30f, Mode(PassiveMode.Event, PassiveTrigger.OnDodge, null), 4);
            // 未登记组合 ⇒ 保守全额 1.00（禁哑 0）
            Assert.Equal(1.00f, Mode(PassiveMode.Event, (PassiveTrigger)99, null), 4);
            // 两参重载 = 无条件容器（hp_below 缺省 / ally_aura 含自己）
            Assert.Equal(0.50f, PassiveEffectRates.ModeWeight(PassiveMode.Conditional, PassiveTrigger.HpBelow), 4);
            Assert.Equal(0.60f, PassiveEffectRates.ModeWeight(PassiveMode.Aura, PassiveTrigger.AllyAura), 4);
        }

        [Fact]
        public void TriggerWeight_HpBelow_TiersByThreshold()
        {
            // hp_pct 边界：≤30 → 0.30；≤40 → 0.40；≤50 → 0.45；>50 / 缺省 / 脏值 → 0.50
            Assert.Equal(0.30f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "30")), 4);
            Assert.Equal(0.30f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "20")), 4);
            Assert.Equal(0.40f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "31")), 4);
            Assert.Equal(0.40f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "40")), 4);
            Assert.Equal(0.45f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "41")), 4);
            Assert.Equal(0.45f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "50")), 4);
            Assert.Equal(0.50f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "51")), 4);
            Assert.Equal(0.50f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "100")), 4);
            // 缺省 / 空容器 / 脏值 ⇒ 0.50（保守，不白送）
            Assert.Equal(0.50f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, new Dictionary<string, string>()), 4);
            Assert.Equal(0.50f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "abc")), 4);
            Assert.Equal(0.50f, Mode(PassiveMode.Conditional, PassiveTrigger.HpBelow, Cond("hp_pct", "")), 4);
        }

        [Fact]
        public void TriggerWeight_AllyAura_ExcludeSelfIs075Factor()
        {
            // 缺键 / 空 / "1" ⇒ 含自己 0.60；"0" ⇒ 0.45（0.60 × 0.75）；脏值按未声明 ⇒ 0.60
            Assert.Equal(0.60f, Mode(PassiveMode.Aura, PassiveTrigger.AllyAura, new Dictionary<string, string>()), 4);
            Assert.Equal(0.60f, Mode(PassiveMode.Aura, PassiveTrigger.AllyAura, Cond(AuraPulseRules.IncludeSelfKey, "1")), 4);
            Assert.Equal(0.45f, Mode(PassiveMode.Aura, PassiveTrigger.AllyAura, Cond(AuraPulseRules.IncludeSelfKey, "0")), 4);
            Assert.Equal(0.60f, Mode(PassiveMode.Aura, PassiveTrigger.AllyAura, Cond(AuraPulseRules.IncludeSelfKey, "abc")), 4);

            // 读侧同一判据：ResolveIncludeSelf 认为「不含自己」⇔ ModeWeight 走 0.45（单源不双写）
            float[] excluded = { 0f };
            Assert.False(AuraPulseRules.ResolveIncludeSelf(excluded));
            Assert.Equal(PassiveEffectRates.WeightAllyAura * PassiveEffectRates.WeightAllyAuraExcludeSelfFactor,
                PassiveEffectRates.ModeWeight(PassiveMode.Aura, PassiveTrigger.AllyAura, Cond(AuraPulseRules.IncludeSelfKey, "0")), 5);
        }

        // ============================================================================================
        // ② 触发几率系数：6 个消费 vs 5 个不消费 + 计价入账
        // ============================================================================================

        [Fact]
        public void ChanceWeight_SixConsumersVsFiveNonConsumers()
        {
            // 消费：事件型 5 个 + 条件型背刺（6 个）
            var consumers = new[]
            {
                Pair(PassiveMode.Event, PassiveTrigger.OnHit),
                Pair(PassiveMode.Event, PassiveTrigger.OnHitTaken),
                Pair(PassiveMode.Event, PassiveTrigger.OnKill),
                Pair(PassiveMode.Event, PassiveTrigger.OnBlock),
                Pair(PassiveMode.Event, PassiveTrigger.OnDodge),
                Pair(PassiveMode.Conditional, PassiveTrigger.Backstab),
            };
            for (int i = 0; i < consumers.Length; i++)
            {
                PassiveMode m = consumers[i].Key;
                PassiveTrigger t = consumers[i].Value;
                Assert.True(PassiveDefParamRules.IsChanceConsumed(m, t), "应消费几率：" + t);
                Assert.Equal(0.5f, PassiveEffectRates.ChanceWeight(m, t, 0.5f), 5);
                Assert.Equal(0.1f, PassiveEffectRates.ChanceWeight(m, t, 0.1f), 5);
                Assert.Equal(1f, PassiveEffectRates.ChanceWeight(m, t, 1f), 5);
            }

            // 不消费：常驻 / 真身激活 / 脱战 / 血量阈值 / 光环（5 个）⇒ 恒 1（写非 100% 也不降价）
            var nonConsumers = new[]
            {
                Pair(PassiveMode.Permanent, PassiveTrigger.None),
                Pair(PassiveMode.TrueBodyLink, PassiveTrigger.TrueBodyActive),
                Pair(PassiveMode.Conditional, PassiveTrigger.OutOfCombat),
                Pair(PassiveMode.Conditional, PassiveTrigger.HpBelow),
                Pair(PassiveMode.Aura, PassiveTrigger.AllyAura),
            };
            for (int i = 0; i < nonConsumers.Length; i++)
            {
                PassiveMode m = nonConsumers[i].Key;
                PassiveTrigger t = nonConsumers[i].Value;
                Assert.False(PassiveDefParamRules.IsChanceConsumed(m, t), "不应消费几率：" + t);
                Assert.Equal(1f, PassiveEffectRates.ChanceWeight(m, t, 0.5f), 5);
                Assert.Equal(1f, PassiveEffectRates.ChanceWeight(m, t, 0f), 5);
            }

            // 脏值/越界按既有 sanitize（PassiveRowShape.ChancePct）：NaN/Inf/≤0 → 0；≥1 → 1
            Assert.Equal(0f, PassiveEffectRates.ChanceWeight(PassiveMode.Event, PassiveTrigger.OnHit, float.NaN), 5);
            Assert.Equal(0f, PassiveEffectRates.ChanceWeight(PassiveMode.Event, PassiveTrigger.OnHit, float.PositiveInfinity), 5);
            Assert.Equal(0f, PassiveEffectRates.ChanceWeight(PassiveMode.Event, PassiveTrigger.OnHit, -1f), 5);
            Assert.Equal(0f, PassiveEffectRates.ChanceWeight(PassiveMode.Event, PassiveTrigger.OnHit, 0f), 5);
            Assert.Equal(1f, PassiveEffectRates.ChanceWeight(PassiveMode.Event, PassiveTrigger.OnHit, 2f), 5);
        }

        [Fact]
        public void Cost_MultipliesChanceOnlyWhenConsumed()
        {
            Assert.Equal(10f, PassiveCost(PassiveMode.Permanent, PassiveTrigger.None, 10f, 0.5f, null), 4);      // 不乘
            Assert.Equal(6f, PassiveCost(PassiveMode.Aura, PassiveTrigger.AllyAura, 10f, 0.5f, null), 4);       // 不乘
            Assert.Equal(5f, PassiveCost(PassiveMode.Conditional, PassiveTrigger.OutOfCombat, 10f, 0.25f, null), 4); // 不乘
            Assert.Equal(2.5f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnHit, 10f, 0.5f, null), 4);       // 10 × 0.5 × 0.5
            Assert.Equal(1.75f, PassiveCost(PassiveMode.Conditional, PassiveTrigger.Backstab, 10f, 0.5f, null), 4); // 10 × 0.35 × 0.5
            Assert.Equal(1.35f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnHitTaken, 10f, 0.3f, null), 4); // 10 × 0.45 × 0.3
            Assert.Equal(1.2f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnKill, 10f, 0.3f, null), 4);      // 10 × 0.40 × 0.3
            Assert.Equal(1.05f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnBlock, 10f, 0.3f, null), 4);    // 10 × 0.35 × 0.3
            Assert.Equal(0.9f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnDodge, 10f, 0.3f, null), 4);     // 10 × 0.30 × 0.3
        }

        [Fact]
        public void Cost_AppliesConditionRefinements()
        {
            // hp_below 分档入价：10 × 0.30 / 0.40 / 0.45 / 0.50
            Assert.Equal(3f, PassiveCost(PassiveMode.Conditional, PassiveTrigger.HpBelow, 10f, 1f, Cond("hp_pct", "30")), 4);
            Assert.Equal(4f, PassiveCost(PassiveMode.Conditional, PassiveTrigger.HpBelow, 10f, 1f, Cond("hp_pct", "35")), 4);
            Assert.Equal(4.5f, PassiveCost(PassiveMode.Conditional, PassiveTrigger.HpBelow, 10f, 1f, Cond("hp_pct", "50")), 4);
            Assert.Equal(5f, PassiveCost(PassiveMode.Conditional, PassiveTrigger.HpBelow, 10f, 1f, Cond("hp_pct", "60")), 4);
            Assert.Equal(5f, PassiveCost(PassiveMode.Conditional, PassiveTrigger.HpBelow, 10f, 1f, null), 4);

            // 光环不含自己：10 × 0.45 = 4.5（含自己 6）
            Assert.Equal(6f, PassiveCost(PassiveMode.Aura, PassiveTrigger.AllyAura, 10f, 1f, null), 4);
            Assert.Equal(4.5f, PassiveCost(PassiveMode.Aura, PassiveTrigger.AllyAura, 10f, 1f, Cond(AuraPulseRules.IncludeSelfKey, "0")), 4);

            // 事件五档：各乘对应折扣
            Assert.Equal(5f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnHit, 10f, 1f, null), 4);
            Assert.Equal(4.5f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnHitTaken, 10f, 1f, null), 4);
            Assert.Equal(4f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnKill, 10f, 1f, null), 4);
            Assert.Equal(3.5f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnBlock, 10f, 1f, null), 4);
            Assert.Equal(3f, PassiveCost(PassiveMode.Event, PassiveTrigger.OnDodge, 10f, 1f, null), 4);
        }

        // ============================================================================================
        // ③ chance 五档下拉（最近档映射 + 控件元数据）
        // ============================================================================================

        [Fact]
        public void ChanceTiers_SingleSourceShape()
        {
            Assert.Equal(new[] { "1", "0.75", "0.5", "0.25", "0.1" }, PassiveChanceTiers.Wires);
            Assert.Equal(new[] { "100%", "75%", "50%", "25%", "10%" }, PassiveChanceTiers.Labels);
            Assert.Equal("100%/75%/50%/25%/10%", PassiveChanceTiers.LabelsText);
            Assert.Equal(5, PassiveChanceTiers.TierCount);
            for (int i = 0; i < PassiveChanceTiers.Wires.Count; i++)
            {
                float parsed;
                Assert.True(SkillParamSyntax.TryParseNumber(PassiveChanceTiers.Wires[i], out parsed));
                Assert.Equal(PassiveChanceTiers.Values[i], parsed, 6);
            }
        }

        [Fact]
        public void ChanceTiers_NearestMapping_RulesAreLocked()
        {
            // 精确档位原样回
            Assert.Equal("1", PassiveChanceTiers.NearestWire(1f));
            Assert.Equal("0.75", PassiveChanceTiers.NearestWire(0.75f));
            Assert.Equal("0.5", PassiveChanceTiers.NearestWire(0.5f));
            Assert.Equal("0.25", PassiveChanceTiers.NearestWire(0.25f));
            Assert.Equal("0.1", PassiveChanceTiers.NearestWire(0.1f));

            // 非档位值取最近：0.3 → 25%（|0.3−0.25| = 0.05 最近）
            Assert.Equal("0.25", PassiveChanceTiers.NearestWire(0.3f));
            Assert.Equal("25%", PassiveChanceTiers.LabelOfText("0.3"));
            // 0.62 → 50%（0.12 vs 到 0.75 的 0.13）
            Assert.Equal("0.5", PassiveChanceTiers.NearestWire(0.62f));
            // 并列（0.625 距 0.5 与 0.75 等距）⇒ 取较高档 75%（规则钉死）
            Assert.Equal("0.75", PassiveChanceTiers.NearestWire(0.625f));
            // 0.375 距 0.25 与 0.5 等距 ⇒ 取较高档 50%
            Assert.Equal("0.5", PassiveChanceTiers.NearestWire(0.375f));
            // 0.8 → 75%（0.05 vs 0.2），0.9 → 100%（0.1 vs 0.15）
            Assert.Equal("0.75", PassiveChanceTiers.NearestWire(0.8f));
            Assert.Equal("1", PassiveChanceTiers.NearestWire(0.9f));
            // 越界/脏值走同一 sanitize（≤0/NaN/Inf → 0 ⇒ 最低档 10%；≥1 → 100%）
            Assert.Equal("0.1", PassiveChanceTiers.NearestWire(0f));
            Assert.Equal("0.1", PassiveChanceTiers.NearestWire(-1f));
            Assert.Equal("0.1", PassiveChanceTiers.NearestWire(float.NaN));
            Assert.Equal("1", PassiveChanceTiers.NearestWire(2f));
            // 文本入口：解析不了 → 缺省 100%（"1"）
            Assert.Equal("1", PassiveChanceTiers.NearestWireOfText("abc"));
            Assert.Equal("1", PassiveChanceTiers.NearestWireOfText(""));
            Assert.Equal("100%", PassiveChanceTiers.LabelOfText("abc"));
            Assert.Equal("10%", PassiveChanceTiers.LabelOfText("0.05"));
        }

        [Fact]
        public void ChanceTiers_IsExactTier()
        {
            Assert.True(PassiveChanceTiers.IsExactTier("1"));
            Assert.True(PassiveChanceTiers.IsExactTier("0.75"));
            Assert.True(PassiveChanceTiers.IsExactTier("0.5"));
            Assert.True(PassiveChanceTiers.IsExactTier("0.25"));
            Assert.True(PassiveChanceTiers.IsExactTier("0.1"));
            Assert.False(PassiveChanceTiers.IsExactTier("0.3"));
            Assert.False(PassiveChanceTiers.IsExactTier("abc"));
            Assert.False(PassiveChanceTiers.IsExactTier(null));
        }

        [Fact]
        public void ChanceMeta_IsSelectWithFiveOptions_AndKeepsNumericBounds()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet("chance", out meta));
            Assert.Equal(SkillDefControlKind.Select, meta.ControlKind);
            Assert.Equal(SkillDefValueType.Float, meta.ValueType);      // 数据仍是 0~1 数值（JSON 类型不变）
            Assert.Equal("1", meta.Default);
            Assert.Equal(new[] { "1", "0.75", "0.5", "0.25", "0.1" }, meta.RangeSpec.Allowed);
            // 数值界保留：lint CheckRange("chance") 靠 HasNumericBounds，老数据 0.3 仍合法
            Assert.True(meta.RangeSpec.HasNumericBounds);
            Assert.Equal(0f, meta.RangeSpec.Min);
            Assert.Equal(1f, meta.RangeSpec.Max);

            // 控件映射：Options 走 RangeSpec.Allowed 单源
            SkillForgeControl control = SkillForgeFieldControls.BuildControl(meta, "0.3");
            Assert.Equal(SkillDefControlKind.Select, control.ControlKind);
            Assert.Equal(new[] { "1", "0.75", "0.5", "0.25", "0.1" }, control.Options);
            Assert.Equal("触发几率", control.Label);

            // 显示中文化：档位值给百分号；老数据非档位值取最近档显示（不擅改存量值）
            Assert.Equal("100%", SkillForgeFieldLabels.EnumValue("chance", "1"));
            Assert.Equal("75%", SkillForgeFieldLabels.EnumValue("chance", "0.75"));
            Assert.Equal("25%", SkillForgeFieldLabels.EnumValue("chance", "0.3"));
            // 存量值本身不动：读侧仍回原始 0.3
            var def = new SkillDefV3 { Kind = SkillDefKind.Passive, SkillId = "dd_custom_tier_probe" };
            def.PassiveChance = 0.3f;
            Assert.Equal(0.3f, def.PassiveChance, 6);
        }

        [Fact]
        public void ChanceLintRange_OldOffTierValueStillAllowed_OutOfRangeStillRed()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "dd_custom_tier_probe",
                WuhunId = "W01",
                Name = "档位探针",
                Enabled = true,
                Cd = 5f,
                CostSpirit = 10f,
                PassiveChance = 0.3f
            };
            SkillDefLintReport ok = SkillDefV3Lint.LintSingle(def);
            Assert.DoesNotContain(ok.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "chance");

            def.PassiveChance = 2f;
            SkillDefLintReport bad = SkillDefV3Lint.LintSingle(def);
            Assert.Contains(bad.Issues, i => i.Code == SkillDefV3Lint.RRangeViolation && i.Field == "chance");
        }

        // ============================================================================================
        // ④ include_self 工坊控件（meta 行 + 五层绑定 + 读写 + 条件显示）
        // ============================================================================================

        [Fact]
        public void IncludeSelf_MetaRow_IsPassiveToggle_VisibleOnlyForAllyAura()
        {
            ForgeFieldMeta meta = PassiveMeta("include_self");
            Assert.Equal("光环也给自己", meta.Label);
            Assert.Equal(ForgeControlKind.Toggle, meta.Control);
            Assert.Equal("1", meta.Default);                 // 缺省 = 含自己
            Assert.Equal("trigger = ally_aura", meta.VisibleWhen);
            Assert.Contains("include_self", meta.Notes ?? "");
            Assert.Contains("60% → 45%", meta.ScoreRule ?? "");

            // 条件显示：ally_aura 露；其余 trigger 不露（同一求值器单源）
            var aura = new SkillDefV3 { Kind = SkillDefKind.Passive, PassiveTrigger = PassiveTrigger.AllyAura, PassiveMode = PassiveMode.Aura };
            var hp = new SkillDefV3 { Kind = SkillDefKind.Passive, PassiveTrigger = PassiveTrigger.HpBelow, PassiveMode = PassiveMode.Conditional };
            var none = new SkillDefV3 { Kind = SkillDefKind.Passive, PassiveTrigger = PassiveTrigger.None, PassiveMode = PassiveMode.Permanent };
            Assert.Contains("include_self", FieldNames(ForgePanelLayerNav.FieldsOf(aura, ForgeFieldMetaTable.LayerPassive)));
            Assert.DoesNotContain("include_self", FieldNames(ForgePanelLayerNav.FieldsOf(hp, ForgeFieldMetaTable.LayerPassive)));
            Assert.DoesNotContain("include_self", FieldNames(ForgePanelLayerNav.FieldsOf(none, ForgeFieldMetaTable.LayerPassive)));
            // 原有 hp_pct 行照旧（未被新行抢位）
            Assert.Contains("hp_pct", FieldNames(ForgePanelLayerNav.FieldsOf(hp, ForgeFieldMetaTable.LayerPassive)));
            Assert.DoesNotContain("hp_pct", FieldNames(ForgePanelLayerNav.FieldsOf(aura, ForgeFieldMetaTable.LayerPassive)));
        }

        [Fact]
        public void IncludeSelf_Binding_ReadsAndWritesPassiveCondition()
        {
            ForgeLayerBinding binding = ForgePanelLayerMap.Find(ForgeFieldMetaTable.LayerPassive, "include_self");
            Assert.NotNull(binding);
            Assert.Equal(ForgeV3Slot.PassiveCondition, binding.Slot);
            Assert.Equal(AuraPulseRules.IncludeSelfKey, binding.Key);
            Assert.Equal("passive_condition.include_self", binding.Path);

            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_aura_probe",
                WuhunId = "W01",
                Name = "光环探针",
                Enabled = true,
                PassiveMode = PassiveMode.Aura,
                PassiveTrigger = PassiveTrigger.AllyAura,
                PassiveChance = 1f
            };
            def.PassiveEffects["damage_pct"] = "10";

            // 缺键：读不到 ⇒ 面板按 Toggle 缺省回填 "1"（= 含自己）；计价 0.60 档
            string value;
            Assert.False(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerPassive, "include_self", out value));
            Assert.Equal(6f, PassiveEffectRates.Cost(def), 4);

            // 关：写 "0" ⇒ 读回 "0"；计价 0.45 档（10 × 0.45 = 4.5）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerPassive, "include_self", "0"));
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerPassive, "include_self", out value));
            Assert.Equal("0", value);
            Assert.Equal(4.5f, PassiveEffectRates.Cost(def), 4);

            // 开：写 "1" ⇒ 读回 "1"；计价回 0.60 档
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerPassive, "include_self", "1"));
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerPassive, "include_self", out value));
            Assert.Equal("1", value);
            Assert.Equal(6f, PassiveEffectRates.Cost(def), 4);

            // 空值 = 删键（TryWriteDict 既有口径）
            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerPassive, "include_self", ""));
            Assert.False(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerPassive, "include_self", out value));
            Assert.Equal(6f, PassiveEffectRates.Cost(def), 4);
        }

        [Fact]
        public void IncludeSelf_ToggleReadback_DefaultIsOn()
        {
            // 面板 BuildMetaFieldRow 的 Toggle 回填口径：读不到 ⇒ meta.Default（"1" ⇒ 开）
            ForgeFieldMeta meta = PassiveMeta("include_self");
            var def = new SkillDefV3 { Kind = SkillDefKind.Passive, PassiveTrigger = PassiveTrigger.AllyAura, PassiveMode = PassiveMode.Aura };
            string current;
            bool read = ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerPassive, "include_self", out current);
            Assert.False(read);
            string shown = read && current != null ? current : meta.Default;
            Assert.Equal("1", shown);

            Assert.True(ForgePanelLayerMap.TryWrite(def, ForgeFieldMetaTable.LayerPassive, "include_self", "0"));
            Assert.True(ForgePanelLayerMap.TryRead(def, ForgeFieldMetaTable.LayerPassive, "include_self", out current));
            Assert.Equal("0", current);
        }

        // ============================================================================================
        // ⑤ 内置 8 条被动分数下降 + 其余不动 + 最小剩余分不变
        // ============================================================================================

        [Fact]
        public void Builtin_Changed8Rows_CostsAreLockedToNewWeights()
        {
            IReadOnlyList<SkillDefV3> defs = LoadDefs();
            // [规格同步 · 2026-12-25 组合拳批] 下列 8 行 + 2 锚点的**数值面**已被组合拳放大（且进累进段），
            // 耗分按实跑同步；条件档位乘区（本测试主题）未动（折扣系数仍 0.45 / 0.40）。
            Assert.Equal(24.7401f, CostOf(defs, "W02_P04a"), 4);
            Assert.Equal(24.7401f, CostOf(defs, "W20_P04a"), 4);
            Assert.Equal(19.6768f, CostOf(defs, "B02_P01a"), 4);
            Assert.Equal(19.6768f, CostOf(defs, "B25_P01a"), 4);
            Assert.Equal(26.7336f, CostOf(defs, "W12_P05a"), 4);
            Assert.Equal(20.8206f, CostOf(defs, "B15_P02a"), 4);
            Assert.Equal(20.8206f, CostOf(defs, "B20_P02a"), 4);
            Assert.Equal(22.5029f, CostOf(defs, "W18_P03a"), 4);

            // 锚点行：W15_P01a 10.5→19.683 / W06_P02a 5.95→20.826
            Assert.Equal(19.683f, CostOf(defs, "W15_P01a"), 3);
            Assert.Equal(20.826f, CostOf(defs, "W06_P02a"), 3);

            // 零负分 + 最小剩余分（[规格同步 · 2026-12-25 组合拳批] 被动放大后最小剩余落到 B01_P08a 0.9981）
            int negative = 0;
            float minTotal = float.MaxValue;
            int passive = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || def.Kind != SkillDefKind.Passive) continue;
                passive++;
                float? total = SkillForgeIntegralRules.Score(def);
                Assert.NotNull(total);
                if (total.Value < 0f) negative++;
                if (total.Value < minTotal) minTotal = total.Value;
            }
            Assert.Equal(984, passive);
            Assert.Equal(0, negative);
            Assert.Equal(0.9981, Math.Round(minTotal, 4));
        }

        // ============================================================================================
        // ⑥ 文案：新口径写入 StatColumnScoreText / ValueColumnScoreText（并说明触发折扣）
        // ============================================================================================

        [Fact]
        public void ScoreTexts_ExplainNewTriggerDiscounts()
        {
            string stat = PassiveEffectRates.StatColumnScoreText();
            string value = PassiveEffectRates.ValueColumnScoreText();
            string discount = PassiveEffectRates.TriggerDiscountText();
            string chance = PassiveEffectRates.ChanceDiscountText();
            Assert.Contains(discount, stat);
            Assert.Contains(discount, value);
            Assert.Contains(chance, stat);
            Assert.Contains(chance, value);
            // 新档位数字现取常量（防文案与权重脱节）
            Assert.Contains("受伤 45%", discount);
            Assert.Contains("翻滚 30%", discount);
            Assert.Contains("光环 60%（不含自己 45%）", discount);
            Assert.Contains("100%/75%/50%/25%/10%", chance);
            // 与主动同口径的「每 1 点扣 X 分」式说法
            Assert.Contains("每 1 点扣", stat);
            // 光环开关行 score 文案也点出折扣变化
            Assert.Contains("60% → 45%", PassiveEffectRates.IncludeSelfScoreText());
        }

        // ---------------- helpers ----------------

        private static KeyValuePair<PassiveMode, PassiveTrigger> Pair(PassiveMode m, PassiveTrigger t)
        {
            return new KeyValuePair<PassiveMode, PassiveTrigger>(m, t);
        }

        private static float Mode(PassiveMode mode, PassiveTrigger trigger, Dictionary<string, string> condition)
        {
            return PassiveEffectRates.ModeWeight(mode, trigger, condition);
        }

        private static Dictionary<string, string> Cond(string key, string value)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal) { { key, value } };
        }

        private static float PassiveCost(PassiveMode mode, PassiveTrigger trigger, float value, float chance, Dictionary<string, string> condition)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = "dd_custom_tier_cost",
                WuhunId = "W01",
                Name = "计价样本",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = mode,
                PassiveTrigger = trigger,
                PassiveChance = chance
            };
            def.PassiveEffects["damage_pct"] = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (condition != null)
            {
                foreach (KeyValuePair<string, string> kv in condition) def.PassiveCondition[kv.Key] = kv.Value;
            }
            return PassiveEffectRates.Cost(def);
        }

        private static ForgeFieldMeta PassiveMeta(string field)
        {
            IReadOnlyList<ForgeFieldMeta> rows = ForgeFieldMetaTable.ForLayer(ForgeFieldMetaTable.LayerPassive);
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].Field, field, StringComparison.Ordinal)) return rows[i];
            }
            Assert.Fail("passive 层缺字段：" + field);
            return null;
        }

        private static List<string> FieldNames(List<ForgeFieldMeta> list)
        {
            var names = new List<string>();
            for (int i = 0; i < list.Count; i++) names.Add(list[i].Field);
            return names;
        }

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
