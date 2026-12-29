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
    /// 被动入池波 · S2（规格 `passive-pool-spec.md` §2 / §9 S2）：V3 被动定义 → <see cref="PassiveSkillRowV2"/> 翻译层
    /// + 入池链（<see cref="SkillCustomGrantRegistry"/> 分支②）+ 授予面 + 宿主装配（源码锁）。
    ///
    /// 锁面（对应规格 §2.2 E1–E6 与 §2.6）：
    ///   ① 翻译真值表：身份/效果/条件/标签/特殊钩子逐字段搬运，`chance` 单位 0..1 → 0..100，`icd` &gt;0 才写；
    ///   ② **一条消费链铁律**：V3 行与 CSV 行在 `PassiveEngine` 里 34 槽逐槽相等（禁第二套公式的回归网）；
    ///   ③ 入池门三分支：壳走原通道 / 效果型被动进 PassiveRows+PassiveEntries（**不进** Entries/Plans） /
    ///      其余拒收且出人话诊断（不静默）；
    ///   ④ `acceptedSkillIds` 陷阱：被动通道不得拿 `built.Plans` 过滤（Plans 只有主动有 plan ⇒ 恒空）；
    ///   ⑤ 授予面：被动占魂技位（FirstFreeNormalSlot 跳过 7）、按键走到 Cast 只报「被动魂技无需释放」；
    ///   ⑥ 双源去重：宿主叠加层 CSV 优先 + 明确告警（`PassiveRuntime` 是 Unity 侧，按既有纪律用源码锁钉）；
    ///   ⑦ 宿主装配三处：LoadCustomDefinitions 同批注册 / 空库同链清 / CustomEntriesOf 并入抽签池。
    /// </summary>
    // 串行域：本类读的是**进程级静态**（SkillSlotRules.ConfiguredMaxSlots 之外的静态只读谓词），
    // 且断言依赖「库顺序 = 定义顺序」的确定性；不挂 StaticRuntimeState 会与就地改静态的用例并行竞态。
    [Collection("StaticRuntimeState")]
    public sealed class PassivePoolChainTests
    {
        // 被动 CSV 表头（SplitDataRows 严格比对，见 SkillCsvV2Parser.PassiveColumns）
        private const string PassiveHeader =
            "skill_id|wuhun_id|slot|name_base|display_desc|mode|trigger|condition|scope_tag|effects|special_handler";

        // ============================================================================================
        // ① 翻译真值表
        // ============================================================================================

        [Fact]
        public void Translate_CarriesIdentityEffectsConditionAndScope()
        {
            SkillDefV3 def = LinkablePassive("dd_custom_p01");
            def.Slot = 3;
            def.Name = "魂力回流";
            def.DisplayDesc = "每息回复魂力";
            def.PassiveMode = PassiveMode.TrueBodyLink;
            def.PassiveTrigger = PassiveTrigger.TrueBodyActive;
            def.PassiveChance = 0.35f;
            def.PassiveIcd = 5f;
            def.PassiveEffects["hp_regen"] = "2";
            def.PassiveEffects["stamina_cost_pct"] = "-4";
            def.PassiveCondition["radius"] = "10";
            def.PassiveCondition["duration"] = "3";
            def.ScopeTag = "  SLASH ";

            PassiveSkillRowV2 row;
            string error;
            Assert.True(PassiveDefRows.TryBuild(def, out row, out error), "翻译失败：" + error);

            Assert.Equal("dd_custom_p01", row.SkillId);
            Assert.Equal("W11", row.WuhunId);
            Assert.Equal(3, row.Slot);
            Assert.Equal("魂力回流", row.NameBase);
            Assert.Equal("每息回复魂力", row.DisplayDesc);
            Assert.Equal(PassiveMode.TrueBodyLink, row.Mode);
            Assert.Equal(PassiveTrigger.TrueBodyActive, row.Trigger);
            Assert.Equal(SkillSpecialHandler.None, row.SpecialHandler);
            Assert.Equal(0, row.Line);

            // 效果原值保真（负值合法）
            Assert.Equal("2", row.Effects.GetRaw("hp_regen"));
            Assert.Equal("-4", row.Effects.GetRaw("stamina_cost_pct"));
            // 条件：chance 百分比 + icd + 容器键三源合一
            Assert.Equal(35f, row.Condition.GetFloat("chance", -1f));
            Assert.Equal(5f, row.Condition.GetFloat("icd", -1f));
            Assert.Equal(10f, row.Condition.GetFloat("radius", -1f));
            Assert.Equal(3f, row.Condition.GetFloat("duration", -1f));
            // 标签归一（去空白 + 小写）
            Assert.Equal(PassiveScopeTags.Slash, row.ScopeTag);
        }

        [Fact]
        public void Translate_ChanceIsPercentifiedAndIcdOnlyWhenPositive()
        {
            SkillDefV3 def = PassiveDef("dd_custom_p02");
            def.PassiveChance = 0.05f;
            def.PassiveIcd = 0f;
            PassiveSkillRowV2 row;
            string error;
            Assert.True(PassiveDefRows.TryBuild(def, out row, out error), error);
            Assert.Equal(5f, row.Condition.GetFloat("chance", -1f));
            Assert.False(row.Condition.Has("icd"), "icd=0 不得写键（与壳行 SynthesizeRow 同口径）");

            // 确定性：缺省 1.0 → 100（不是 1）
            Assert.True(PassiveDefRows.TryBuild(PassiveDef("dd_custom_p03"), out row, out error), error);
            Assert.Equal(100f, row.Condition.GetFloat("chance", -1f));

            // 脏值：NaN / 负数 / >1 都由 ChancePct 单源归一（禁在这里另写一套）
            def.PassiveChance = float.NaN;
            Assert.True(PassiveDefRows.TryBuild(def, out row, out error), error);
            Assert.Equal(0f, row.Condition.GetFloat("chance", -1f));
        }

        [Fact]
        public void Translate_EffectsRawIsCanonicalSortedFold()
        {
            SkillDefV3 def = PassiveDef("dd_custom_p04");
            def.PassiveEffects["hp_regen"] = "2";
            def.PassiveEffects["stamina_cost_pct"] = "-4";
            PassiveSkillRowV2 row;
            string error;
            Assert.True(PassiveDefRows.TryBuild(def, out row, out error), error);
            // 折叠串 = S1 单源谓词的同一条（键 Ordinal 升序；与 CSV effects 列同一线语法）
            Assert.Equal("hp_regen=2;stamina_cost_pct=-4", row.Effects.Raw);
            Assert.Equal(PassiveDefParamRules.Fold(def.PassiveEffects), row.Effects.Raw);
        }

        [Fact]
        public void Translate_EmptyScopeTagStaysEmpty_AndConditionEmptyKeepsRawEmpty()
        {
            SkillDefV3 def = PassiveDef("dd_custom_p05");
            def.ScopeTag = "   ";
            PassiveSkillRowV2 row;
            string error;
            Assert.True(PassiveDefRows.TryBuild(def, out row, out error), error);
            Assert.Equal("", row.ScopeTag);
            // 无条件容器 ⇒ Condition.Raw 恒空（与壳行逐字节一致，防「顺手规范化」改变既有壳行）
            Assert.Equal("", row.Condition.Raw);
        }

        [Fact]
        public void Translate_SpecialHandlerIsPassedThrough()
        {
            // 模块组装化批 B5b：`death_ward_seal` 已硬退役，本锁改用留存值（`conjure_food`）继续钉
            // 「被动行原样透传 handler」这一行为本身（与具体哪一个钩子无关）。
            SkillDefV3 def = PassiveDef("dd_custom_p06");
            def.SpecialHandler = SkillSpecialHandler.ConjureFood;
            PassiveSkillRowV2 row;
            string error;
            Assert.True(PassiveDefRows.TryBuild(def, out row, out error), error);
            Assert.Equal(SkillSpecialHandler.ConjureFood, row.SpecialHandler);
        }

        [Fact]
        public void Translate_Rejects_NonPassive_AndMissingEffects()
        {
            PassiveSkillRowV2 row;
            string error;
            SkillDefV3 active = PassiveDef("dd_custom_p07");
            active.Kind = SkillDefKind.Active;
            Assert.False(PassiveDefRows.TryBuild(active, out row, out error));
            Assert.Contains("不是被动定义", error);

            SkillDefV3 empty = PassiveDef("dd_custom_p08");
            empty.PassiveEffects.Clear();
            Assert.False(PassiveDefRows.TryBuild(empty, out row, out error));
            Assert.Contains("passive_effects 为空", error);

            Assert.False(PassiveDefRows.TryBuild(null, out row, out error));
            Assert.NotNull(error);
        }

        [Theory]
        [InlineData("dmg_pct", "9", "不接受参数 'dmg_pct'")]  // 未知键（35 键白名单外）
        [InlineData("hp_regen", "abc", "不是数字")]           // 非数字
        [InlineData("hp_regen", "0", "写成 0 等于没有效果")]   // 写 0（等价没写）
        public void Translate_RejectsEffectValueDomain_ReusingS1Predicate(string key, string value, string expect)
        {
            SkillDefV3 def = PassiveDef("dd_custom_p09");
            def.PassiveEffects[key] = value;
            PassiveSkillRowV2 row;
            string error;
            Assert.False(PassiveDefRows.TryBuild(def, out row, out error));
            Assert.Contains("passive_effects", error);
            Assert.Contains(expect, error);
        }

        [Fact]
        public void Translate_RejectsConditionOnTriggerNone_AndTopLevelizedChance()
        {
            // trigger=none 不收条件（判据单源 = 既有 TryParseCondition，CSV 侧同一条）
            SkillDefV3 def = PassiveDef("dd_custom_p10");
            def.PassiveCondition["radius"] = "10";
            PassiveSkillRowV2 row;
            string error;
            Assert.False(PassiveDefRows.TryBuild(def, out row, out error));
            Assert.Contains("passive_condition", error);

            // chance/icd 已顶层化，写进容器 = 第二份口径 ⇒ 拒
            SkillDefV3 dup = PassiveDef("dd_custom_p11");
            dup.PassiveCondition[SkillParamRules.ChanceKey] = "50";
            Assert.False(PassiveDefRows.TryBuild(dup, out row, out error));
            Assert.Contains(SkillParamRules.ChanceKey, error);
        }

        // ============================================================================================
        // ② 一条消费链铁律：V3 行与 CSV 行在引擎里逐槽相等
        // ============================================================================================

        [Fact]
        public void Translate_EqualsCsvPath_AllThirtyFourSlots_AndScopeModifier()
        {
            // 同一份数据两条路径：V3 定义（翻译层）与 CSV 行（M2 解析器）→ 同一个 PassiveEngine.Compute
            SkillDefV3 def = PassiveDef("dd_custom_eq01");
            def.PassiveMode = PassiveMode.TrueBodyLink;
            def.PassiveTrigger = PassiveTrigger.TrueBodyActive;
            def.PassiveChance = 0.5f;
            def.PassiveIcd = 0f;   // icd 只对离散事件触发器生效（状态型 trigger 写 icd 会被 TryParseCondition 硬拒）
            def.PassiveEffects["hp_regen"] = "2";
            def.PassiveEffects["damage_pct"] = "6";
            def.PassiveEffects["res_all_pct"] = "5";   // 3 键 ⇒ 帽 10 = 内置 max 5 × 4 × 0.5（×4 翻倍后；5 在帽内合法）
            def.PassiveCondition["radius"] = "10";
            def.PassiveCondition["duration"] = "3";
            def.ScopeTag = "slash";

            var errors = new List<string>();
            List<PassiveSkillRowV2> csvRows = SkillCsvV2Parser.ParsePassiveCsv(
                PassiveHeader + "\n"
                + "dd_custom_eq01|W11|0|测试被动|测试用被动|true_body_link|true_body_active|chance=50;duration=3;radius=10|slash|damage_pct=6;hp_regen=2;res_all_pct=5|\n",
                "passive_skill_defs.csv", errors);
            Assert.Empty(errors);
            PassiveSkillRowV2 csvRow = Assert.Single(csvRows);

            PassiveSkillRowV2 v3Row;
            string error;
            Assert.True(PassiveDefRows.TryBuild(def, out v3Row, out error), error);

            // 引擎输入等价：效果/条件/标签逐键相等（值按 wire 键读，不依赖书写顺序）
            foreach (string key in csvRow.Effects.Keys)
            {
                Assert.Equal(csvRow.Effects.GetRaw(key), v3Row.Effects.GetRaw(key));
            }
            Assert.Equal(csvRow.Condition.GetFloat("chance", -1f), v3Row.Condition.GetFloat("chance", -1f));
            Assert.Equal(csvRow.Condition.GetFloat("icd", -1f), v3Row.Condition.GetFloat("icd", -1f));
            Assert.Equal(csvRow.Condition.GetFloat("radius", -1f), v3Row.Condition.GetFloat("radius", -1f));
            Assert.Equal(csvRow.Condition.GetFloat("duration", -1f), v3Row.Condition.GetFloat("duration", -1f));
            Assert.Equal(PassiveScopeTags.Normalize(csvRow.ScopeTag), v3Row.ScopeTag);
            Assert.Equal(csvRow.Mode, v3Row.Mode);
            Assert.Equal(csvRow.Trigger, v3Row.Trigger);

            // 34 槽逐槽相等（含年份/词缀衰减、抗性封顶、真身放大）
            var ctx = new PassiveContext { SoulId = "W11" };
            var ctxTrueBody = new PassiveContext { SoulId = "W11", IsTrueBodyActive = true };
            foreach (var useTrueBody in new[] { false, true })
            {
                PassiveAggregateResult fromCsv = PassiveEngine.Compute(
                    new[] { new PassiveSkillEntry(csvRow, 10f, 1) }, useTrueBody ? ctxTrueBody : ctx);
                PassiveAggregateResult fromV3 = PassiveEngine.Compute(
                    new[] { new PassiveSkillEntry(v3Row, 10f, 1) }, useTrueBody ? ctxTrueBody : ctx);
                for (int i = 0; i < PassiveSlotKeys.SlotCount; i++)
                {
                    Assert.Equal(fromCsv.Get((PassiveSlot)i), fromV3.Get((PassiveSlot)i));
                }
                Assert.Equal(fromCsv.AppliedResistCapPct, fromV3.AppliedResistCapPct);
                Assert.Equal(fromCsv.TrueBodyAuras.Count, fromV3.TrueBodyAuras.Count);
                for (int i = 0; i < fromCsv.TrueBodyAuras.Count; i++)
                {
                    Assert.Equal(fromCsv.TrueBodyAuras[i].Radius, fromV3.TrueBodyAuras[i].Radius);
                    Assert.Equal(fromCsv.TrueBodyAuras[i].ScopeTag, fromV3.TrueBodyAuras[i].ScopeTag);
                    for (int s = 0; s < PassiveSlotKeys.SlotCount; s++)
                    {
                        Assert.Equal(fromCsv.TrueBodyAuras[i].Delta.Get((PassiveSlot)s),
                            fromV3.TrueBodyAuras[i].Delta.Get((PassiveSlot)s));
                    }
                }
            }

            // 流派修饰乘区同源（scope_tag 走 EvaluateScopeModifier，不进常驻汇总）
            var tags = new[] { "slash" };
            PassiveScopeModifier csvMod = PassiveEngine.EvaluateScopeModifier(
                new[] { new PassiveSkillEntry(csvRow, 10f, 1) }, ctx, "slash", tags);
            PassiveScopeModifier v3Mod = PassiveEngine.EvaluateScopeModifier(
                new[] { new PassiveSkillEntry(v3Row, 10f, 1) }, ctx, "slash", tags);
            Assert.Equal(csvMod.DamageMult, v3Mod.DamageMult);
            Assert.Equal(csvMod.RadiusMult, v3Mod.RadiusMult);
            Assert.Equal(csvMod.ControlDurationMult, v3Mod.ControlDurationMult);
            Assert.Equal(csvMod.StaggerMult, v3Mod.StaggerMult);
            Assert.True(csvMod.DamageMult > 1f, "夹具没吃到流派修饰，等价断言会变成空话");
        }

        [Fact]
        public void Translate_EffectKeys_AllResolveToPassiveSlots_NoSilentDrop()
        {
            // 引擎按 PassiveSlotKeys 落槽，落不上的键会被静默跳过（= 配了没有效果）。
            // 36 个效果白名单键必须全部能落槽，否则 V3 能写进「必然无感」的定义。
            Assert.Equal(36, SkillParamRules.EffectKeys.Count);
            for (int i = 0; i < SkillParamRules.EffectKeys.Count; i++)
            {
                PassiveSlot slot;
                Assert.True(PassiveSlotKeys.TryResolve(SkillParamRules.EffectKeys[i], out slot),
                    "效果键「" + SkillParamRules.EffectKeys[i] + "」没有对应的被动槽位：引擎会静默丢弃");
            }
        }

        // ============================================================================================
        // ③ 入池门（E1 / E3 / E4 / 分支互斥 / manual / fixed）
        // ============================================================================================

        [Fact]
        public void Entrance_EffectPassive_GoesToPassiveChannelOnly()
        {
            SkillDefV3 def = PassiveDef("dd_custom_pool01");
            def.PassiveEffects["hp_regen"] = "2";

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { def });

            Assert.Empty(built.Diagnostics);
            // 被动通道：行 + 抽签条目各一条
            var row = Assert.Single(built.PassiveRows);
            Assert.Equal("dd_custom_pool01", row.SkillId);
            Assert.Equal("2", row.Effects.GetRaw("hp_regen"));
            var entry = Assert.Single(built.PassiveEntries);
            Assert.Equal("dd_custom_pool01", entry.SkillId);
            Assert.Equal("W11", entry.WuhunId);
            Assert.Equal(SkillIdFormat.TypePassive, entry.Type);
            Assert.Equal(1, entry.MinRing);
            Assert.Equal(0, entry.FixedRing);
            Assert.Equal(1f, entry.Weight);
            // 主动面零污染（s_customSkillIds 的三个消费者都吃 Entries/Plans）
            Assert.Empty(built.Entries);
            Assert.Empty(built.Plans);
            Assert.Equal(0, built.SkippedCount);
            // 显示条目同源登记（否则已学被动会被判「定义已不在定义库」而刷假告警）
            var display = Assert.Single(built.DisplayDefs);
            Assert.Equal("dd_custom_pool01", display.SkillId);
            Assert.Equal(SkillIdFormat.TypePassive, display.Type);
        }

        [Fact]
        public void Entrance_NoEffectsNoLink_RejectedWithHumanDiagnostic()
        {
            SkillDefV3 def = PassiveDef("dd_custom_dead");
            def.PassiveEffects.Clear();

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { def });

            Assert.Empty(built.PassiveRows);
            Assert.Empty(built.PassiveEntries);
            Assert.Equal(1, built.SkippedCount);
            string diag = Assert.Single(built.Diagnostics);
            Assert.Contains("被动", diag);
            Assert.Contains("passive_effects", diag);
            Assert.Contains("passive_link", diag);
            // 不静默：文案必须给出下一步
            Assert.Contains("请补", diag);
        }

        [Fact]
        public void Entrance_ConditionOnlyContainer_IsStillRejected_WithHint()
        {
            SkillDefV3 def = PassiveDef("dd_custom_condonly");
            def.PassiveEffects.Clear();
            def.PassiveCondition["radius"] = "10";

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { def });

            Assert.Empty(built.PassiveRows);
            string diag = Assert.Single(built.Diagnostics);
            Assert.Contains("没有 passive_effects", diag);
        }

        [Fact]
        public void Entrance_LintRed_RejectedWithRuleCode()
        {
            // 既有 lint 红之一（缺名字）：与主动同一条门，诊断必须带规则码
            SkillDefV3 noName = PassiveDef("dd_custom_noname");
            noName.Name = "";
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { noName });
            Assert.Empty(built.PassiveRows);
            Assert.Equal(1, built.SkippedCount);
            Assert.Contains("lint 红", built.Diagnostics[0]);
            Assert.Contains(SkillDefV3Lint.RRequiredName, built.Diagnostics[0]);

            // 基线形态 id（会被归一化撞基线）同样拒
            SkillDefV3 baselineShape = PassiveDef("W01_P03");
            SkillCustomRegistryResult built2 = SkillCustomGrantRegistry.Build(new[] { baselineShape });
            Assert.Empty(built2.PassiveRows);
            Assert.Contains(SkillDefV3Lint.RSkillIdBaselineShape, built2.Diagnostics[0]);
        }

        [Fact]
        public void Entrance_SharedWuhunPassive_RejectedByLintRed()
        {
            // 共享哨兵只支持主动技（S2 之后效果型被动会走到 LintSingle 这条门，不再是「早退绕过」）
            SkillDefV3 def = PassiveDef("dd_custom_shared");
            def.WuhunId = SkillDefV3Wire.SharedWuhunId;
            def.SharedFor.Add("W11");

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { def });

            Assert.Empty(built.PassiveRows);
            Assert.Contains(SkillDefV3Lint.RSharedWuhunRequiresActive, built.Diagnostics[0]);
        }

        [Fact]
        public void Entrance_FixedRing7_Rejected_AndManualCounted_AndFixedWithoutRingRejected()
        {
            SkillDefV3 trueBody = PassiveDef("dd_custom_truebody");
            trueBody.AcquireMode = SkillDefAcquireMode.Fixed;
            trueBody.FixedRing = SkillSlotRules.TrueBodySlot;
            SkillCustomRegistryResult b1 = SkillCustomGrantRegistry.Build(new[] { trueBody });
            Assert.Empty(b1.PassiveRows);
            Assert.Contains("真身", b1.Diagnostics[0]);

            SkillDefV3 manual = PassiveDef("dd_custom_manual");
            manual.AcquireMode = SkillDefAcquireMode.Manual;
            SkillCustomRegistryResult b2 = SkillCustomGrantRegistry.Build(new[] { manual });
            Assert.Empty(b2.PassiveRows);
            Assert.Empty(b2.Diagnostics);       // 仅直授不是异常
            Assert.Equal(1, b2.ManualCount);

            SkillDefV3 fixedNoRing = PassiveDef("dd_custom_fixednor");
            fixedNoRing.AcquireMode = SkillDefAcquireMode.Fixed;
            fixedNoRing.FixedRing = 0;
            SkillCustomRegistryResult b3 = SkillCustomGrantRegistry.Build(new[] { fixedNoRing });
            Assert.Empty(b3.PassiveRows);
            Assert.Contains("fixed_ring=0", b3.Diagnostics[0]);
        }

        [Fact]
        public void Entrance_FixedRingAndVariantGroup_CarriedIntoPentEntry()
        {
            SkillDefV3 def = PassiveDef("dd_custom_fixed2");
            def.AcquireMode = SkillDefAcquireMode.Fixed;
            def.FixedRing = 2;
            def.MinRing = 3;
            def.Weight = 0.5f;
            def.VariantGroup = "g_passive";

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { def });

            var entry = Assert.Single(built.PassiveEntries);
            Assert.Equal(2, entry.FixedRing);
            Assert.Equal(3, entry.MinRing);
            Assert.Equal(0.5f, entry.Weight);
            Assert.Equal("g_passive", entry.VariantGroup);
            Assert.Single(built.PassiveRows);
        }

        [Fact]
        public void Entrance_SameWuhunSameRing_TwoFixedPassives_OnlyFirst()
        {
            SkillDefV3 first = PassiveDef("dd_custom_fx1");
            first.AcquireMode = SkillDefAcquireMode.Fixed;
            first.FixedRing = 4;
            SkillDefV3 second = PassiveDef("dd_custom_fx2");
            second.AcquireMode = SkillDefAcquireMode.Fixed;
            second.FixedRing = 4;

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { first, second });

            var entry = Assert.Single(built.PassiveEntries);
            Assert.Equal("dd_custom_fx1", entry.SkillId);
            Assert.Contains("同环只收 1 个", built.Diagnostics[0]);
        }

        [Fact]
        public void Entrance_DuplicateIdAcrossKinds_OnlyFirst()
        {
            SkillDefV3 active = ActiveDef("dd_custom_dup");
            SkillDefV3 passive = PassiveDef("dd_custom_dup");

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { active, passive });

            Assert.Single(built.Entries);          // 主动先收
            Assert.Empty(built.PassiveRows);       // 被动同 id 被拒（同一张 id 账）
            Assert.Contains("skill_id 重复", built.Diagnostics[0]);

            SkillCustomRegistryResult reversed = SkillCustomGrantRegistry.Build(new[] { passive, active });
            Assert.Single(reversed.PassiveEntries);
            Assert.Empty(reversed.Entries);
        }

        [Fact]
        public void Entrance_DisabledPassive_NoPoolNoAlarm()
        {
            SkillDefV3 def = PassiveDef("dd_custom_off");
            def.Enabled = false;
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { def });
            Assert.Empty(built.PassiveRows);
            Assert.Empty(built.Diagnostics);
            Assert.Equal(0, built.SkippedCount);
        }

        [Fact]
        public void Entrance_LibraryLintRed_RemovesPassiveFromPool()
        {
            // 库级红：变体组内混类型（主动 + 被动同组）——判据单源 SkillDefV3Lint.LintLibrary，
            // 被动必须与主动一样被「库级门」摘掉（否则一条库级红的定义照样在池里）。
            SkillDefV3 active = ActiveDef("dd_custom_mixact");
            active.VariantGroup = "g_mixed";
            SkillDefV3 passive = PassiveDef("dd_custom_mixpas");
            passive.VariantGroup = "g_mixed";

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { active, passive });

            Assert.Single(built.Entries);
            Assert.Empty(built.PassiveRows);
            Assert.Empty(built.PassiveEntries);
            Assert.Contains(SkillDefV3Lint.RVariantGroupTypeMismatch, string.Join(" | ", built.Diagnostics));
        }

        // ============================================================================================
        // ④ acceptedSkillIds 陷阱（Plans 恒空也能入池）
        // ============================================================================================

        [Fact]
        public void AcceptedSkillIdsTrap_PassivePoolsWithEmptyPlans_AndSourceStaysFreeOfIt()
        {
            SkillDefV3 passive = PassiveDef("dd_custom_trap");
            SkillDefV3 active = ActiveDef("dd_custom_trapact");

            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { active, passive });

            // 行为锁：Plans 里只有主动（被动恒无 plan）⇒ 若有人拿 Plans 当「接受面」，被动会恒空
            Assert.Single(built.Plans);
            Assert.Equal("dd_custom_trapact", built.Plans[0].SkillId);
            Assert.Single(built.PassiveEntries);

            // 源码锁：被动分支方法体内不得出现 Plans / acceptedSkillIds（防有人「顺手统一接受面」）
            string body = MethodBody("src", "Core", "SkillCatalog.cs",
                "private static void AcceptEffectPassive(SkillDefV3 def, string id, SkillDefLintOptions lintOptions,");
            Assert.DoesNotContain("Plans", body, StringComparison.Ordinal);
            Assert.DoesNotContain("acceptedSkillIds", body, StringComparison.Ordinal);
            Assert.Contains("PassiveDefRows.TryBuild", body);
        }

        // ============================================================================================
        // ⑤ 授予面：占魂技位、不占按键
        // ============================================================================================

        [Fact]
        public void Grant_PassiveOccupiesNormalSlot_AndSkipsTrueBodySlot()
        {
            var used = new HashSet<int>();
            Assert.Equal(1, SkillSlotRules.FirstFreeNormalSlot(s => used.Contains(s)));

            used.Add(1); used.Add(2);
            Assert.Equal(3, SkillSlotRules.FirstFreeNormalSlot(s => used.Contains(s)));

            // 1..6 占满 ⇒ 跳过第 7 位（真身专属）落到 8
            for (int s = 1; s <= 6; s++) used.Add(s);
            Assert.Equal(8, SkillSlotRules.FirstFreeNormalSlot(s => used.Contains(s)));
            used.Add(8);
            Assert.Equal(9, SkillSlotRules.FirstFreeNormalSlot(s => used.Contains(s)));
            used.Add(9);
            Assert.Equal(0, SkillSlotRules.FirstFreeNormalSlot(s => used.Contains(s)));   // 满位
            // 被动与主动同一套定位规则：第 7 位永远不可被普通技（含被动）占用
            Assert.True(SkillSlotRules.IsReservedSlot(SkillSlotRules.TrueBodySlot));
        }

        [Fact]
        public void Grant_RefreshAggregatesTranslatedRow_ToHpRegenTwo()
        {
            // E2 的数值面：抽到的被动行经 RefreshPassiveBonus → 账本这条链的引擎输入
            // （此用例锁「引擎吃到的就是 2」；宿主写账本的接线由下方源码锁钉）
            SkillDefV3 def = PassiveDef("dd_custom_grant01");
            def.PassiveEffects["hp_regen"] = "2";
            SkillCustomRegistryResult built = SkillCustomGrantRegistry.Build(new[] { def });
            PassiveSkillRowV2 row = Assert.Single(built.PassiveRows);

            var ctx = new PassiveContext { SoulId = "W11" };
            PassiveAggregateResult agg = PassiveEngine.Compute(new[] { new PassiveSkillEntry(row, 10f, 1) }, ctx);
            Assert.Equal(2f, agg.HpRegen);
            // 年份不放大（10 年 = 1.0）；年份真的进链（100 年 → +15%），证明没有旁路公式
            Assert.Equal(2f * 1.15f, PassiveEngine.Compute(new[] { new PassiveSkillEntry(row, 100f, 1) }, ctx).HpRegen);
            // 词缀数 >1 走词缀衰减（同一个 Accumulate）
            Assert.Equal(2f * 0.7f, PassiveEngine.Compute(new[] { new PassiveSkillEntry(row, 10f, 2) }, ctx).HpRegen);
        }

        [Fact]
        public void Grant_HostAppliesPassiveToFirstFreeSlot_AndKeysOnlyReportPassiveSkill()
        {
            string applyGrant = MethodBody("src", "SkillSystem.cs",
                "private static LearnedSkill ApplyGrant(SoulState soul, List<LearnedSkill> learned, SkillGrantEntry def, string affixCsv, int ringYear)");
            // 主动/被动共用一套落位与刷新（被动不另写分支 = 不占按键的实现前提）
            Assert.Contains("SkillSlotRules.FirstFreeNormalSlot(", applyGrant);
            Assert.Contains("soul.RefreshPassiveBonus();", applyGrant);
            Assert.DoesNotContain("TypePassive", applyGrant);   // 落位不给被动开小灶

            string cast = MethodBody("src", "SkillSystem.cs", "public static bool Cast(SoulState soul, Player player, int slot)");
            // 按键落到被动槽 ⇒ 只报「被动魂技无需释放」，不施放（既有行为，S2 不改）
            Assert.Contains("SkillCastFailure.PassiveSkill", cast);

            // 池装配：被动条目按 wuhun_id 并入（CustomEntriesOf 是唯一展开点）
            string entriesOf = MethodBody("src", "SkillSystem.cs", "private static List<SkillGrantEntry> CustomEntriesOf(string wuhunId)");
            Assert.Contains("SkillCustomGrantRegistry.CopyPassiveEntriesFor(wuhunId, built.PassiveEntries, mine);", entriesOf);
        }

        // ============================================================================================
        // ⑥ 双源去重（CSV 优先）+ 叠加层重放（宿主源码锁）
        // ============================================================================================

        [Fact]
        public void Runtime_Overlay_IsReplayedAfterCsvRebuild_InBothTails()
        {
            string runtime = Code("src", "PassiveRuntime.cs");
            string register = MethodBody("src", "PassiveRuntime.cs", "public static void RegisterDefinitions(IEnumerable<PassiveSkillRowV2> rows)");
            string clear = MethodBody("src", "PassiveRuntime.cs", "public static void ClearDefinitions()");

            // 两个整表重建点都必须重放（少一处 = 「先登记被动、后加载 CSV」把行静默抹掉）
            Assert.Contains("ApplyCustomDefRowsNoBump();", register);
            Assert.Contains("ApplyCustomDefRowsNoBump();", clear);
            // 顺序：CSV 行 → 壳行 → 效果行（壳行/效果行都在 CSV 之后，且顺序固定）
            Assert.True(register.IndexOf("ApplyCustomLinkRowsNoBump();", StringComparison.Ordinal)
                < register.IndexOf("ApplyCustomDefRowsNoBump();", StringComparison.Ordinal));
            Assert.True(clear.IndexOf("ApplyCustomLinkRowsNoBump();", StringComparison.Ordinal)
                < clear.IndexOf("ApplyCustomDefRowsNoBump();", StringComparison.Ordinal));

            // 全文件恰好 3 处调用（RegisterCustomDefRows + 两个重建点）；多一处 = 出现了第三份重放
            Assert.Equal(3, CountOf(runtime, "ApplyCustomDefRowsNoBump();"));
            Assert.Equal(1, CountOf(runtime, "private static void ApplyCustomDefRowsNoBump()"));
            Assert.Equal(1, CountOf(runtime, "private static void RemoveCustomDefRowsNoBump()"));
        }

        [Fact]
        public void Runtime_Overlay_CsvWinsOnSameId_WithExplicitWarning()
        {
            string apply = MethodBody("src", "PassiveRuntime.cs", "private static void ApplyCustomDefRowsNoBump()");
            int guard = apply.IndexOf("if (s_defsBySkillId.ContainsKey(id))", StringComparison.Ordinal);
            int assign = apply.IndexOf("s_defsBySkillId[id] = row;", StringComparison.Ordinal);
            Assert.True(guard > 0, "缺少「CSV 已有同 id」的优先判据");
            Assert.True(assign > guard, "CSV 优先判据必须在赋值之前");
            // 不许静默：必须有告警（且点名 CSV 优先 / 不抢占）
            Assert.Contains("LogWarning", apply);
            Assert.Contains("CSV 优先", apply);
            Assert.Contains("不抢占", apply);
            Assert.Contains("[PassiveDef]", apply);
            // 名字回查表也要随登记（否则按名字解析不到已学被动）
            Assert.Contains("s_defsByWuhunName[", apply);
        }

        [Fact]
        public void Runtime_Overlay_UsesItsOwnIdLedger_AndClearsOnEmptyLibrary()
        {
            string runtime = Code("src", "PassiveRuntime.cs");
            // 独立 id 账：不得与壳行共用（共用会让「摘壳行」把效果行一起摘掉）
            Assert.Contains("private static readonly HashSet<string> s_customDefRowIds", runtime);
            Assert.Contains("public static int CustomDefRowCount", runtime);
            Assert.Contains("public static void ClearCustomDefRows()", runtime);
            int removeDef = runtime.IndexOf("RemoveCustomDefRowsNoBump();", StringComparison.Ordinal);
            Assert.True(removeDef > 0);
            // 清空路径不得复用壳行的移除函数写效果行的账
            string removeBody = MethodBody("src", "PassiveRuntime.cs", "private static void RemoveCustomDefRowsNoBump()");
            Assert.Contains("s_customDefRowIds.Clear();", removeBody);
            Assert.DoesNotContain("s_customLinkRowIds", removeBody);
            // 注册尾部必须刷新被动账本（与壳行同款）
            string register = MethodBody("src", "PassiveRuntime.cs", "public static void RegisterCustomDefRows(IReadOnlyList<PassiveSkillRowV2> rows)");
            Assert.Contains("RefreshPassiveBonus();", register);
            Assert.Contains("s_registryVersion++;", register);
        }


        [Fact]
        public void CopyPassiveEntriesFor_FiltersByExactWuhun_Dedupes_AndRefusesSharedSentinel()
        {
            var all = new List<SkillGrantEntry>
            {
                SkillGrantEntry.FromFields("p_a", "W11", SkillIdFormat.TypePassive, "", "甲", 0, 1, 0, 1f),
                SkillGrantEntry.FromFields("p_a", "W11", SkillIdFormat.TypePassive, "", "甲", 0, 1, 0, 1f),   // 同 id 重份
                SkillGrantEntry.FromFields("p_b", "W12", SkillIdFormat.TypePassive, "", "乙", 0, 1, 0, 1f),   // 别的武魂
                SkillGrantEntry.FromFields("p_shared", SkillDefV3Wire.SharedWuhunId, SkillIdFormat.TypePassive, "", "丙", 0, 1, 0, 1f)
            };

            var mine = new List<SkillGrantEntry>();
            SkillCustomGrantRegistry.CopyPassiveEntriesFor("W11", all, mine);
            var only = Assert.Single(mine);
            Assert.Equal("p_a", only.SkillId);

            var sharedPool = new List<SkillGrantEntry>();
            SkillCustomGrantRegistry.CopyPassiveEntriesFor(SkillDefV3Wire.SharedWuhunId, all, sharedPool);
            Assert.Empty(sharedPool);   // 哨兵不是可授池

            var nullSafe = new List<SkillGrantEntry>();
            SkillCustomGrantRegistry.CopyPassiveEntriesFor(null, all, nullSafe);
            Assert.Empty(nullSafe);
            SkillCustomGrantRegistry.CopyPassiveEntriesFor("W11", null, nullSafe);
            Assert.Empty(nullSafe);
        }

        // ============================================================================================
        // ⑦ 零第二套公式（翻译层自身不得有乘率算术/引擎依赖）
        // ============================================================================================

        // ============================================================================================
        // 辅助
        // ============================================================================================

        /// <summary>最小可用被动定义：permanent/none + hp_regen=2（无 condition，避免 trigger=none 拒收）。</summary>
        private static SkillDefV3 LinkablePassive(string skillId)
        {
            return BasePassive(skillId);
        }

        private static SkillDefV3 PassiveDef(string skillId)
        {
            return BasePassive(skillId);
        }

        private static SkillDefV3 BasePassive(string skillId)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Passive,
                SkillId = skillId,
                WuhunId = "W11",
                Slot = 0,
                Name = "测试被动",
                DisplayDesc = "测试用被动",
                Enabled = true,
                DefVersion = PassiveDefParamRules.ContainerDefVersion,
                PassiveMode = PassiveMode.Permanent,
                PassiveTrigger = PassiveTrigger.None,
                PassiveChance = 1f,
                PassiveIcd = 0f,
                MinRing = 1,
                Weight = 1f
            };
            def.PassiveEffects["hp_regen"] = "2";
            return def;
        }

        private static SkillDefV3 ActiveDef(string skillId)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = skillId,
                WuhunId = "W11",
                School = "强攻",
                Name = "测试主动",
                DescAuto = true,
                Enabled = true,
                DefVersion = 3,
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant,
                Cd = 5f,
                CostSpirit = 10f
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            return def;
        }

        private static string MethodBody(params string[] parts)
        {
            // 末位为签名锚点，其余为相对路径
            string signature = parts[parts.Length - 1];
            var path = new string[parts.Length - 1];
            Array.Copy(parts, path, path.Length);
            return SourceLockKit.ExtractMethodBody(ReadSource(path), signature);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0, idx = 0;
            while (true)
            {
                idx = text.IndexOf(needle, idx, StringComparison.Ordinal);
                if (idx < 0) return count;
                count++;
                idx += needle.Length;
            }
        }

        /// <summary>源码原文（保留注释）；需要断言"不含注释里的字眼"时用 StripComments 预处理。</summary>
        private static string ReadSource(params string[] relativeParts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(relativeParts)), Encoding.UTF8);
        }

        /// <summary>剥注释后的源码（含字面量的文本原样保留）：用于"某字眼在代码里一次都不许出现"的锁。</summary>
        private static string Code(params string[] relativeParts)
        {
            return SourceLockKit.StripComments(ReadSource(relativeParts).Replace("\r\n", "\n"));
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
