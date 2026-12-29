using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// v3.2 第 2 步「属性源四链」xUnit 契约（player-forge build 路线 §1/§2/§5）：
    ///   A 区 词表单源（七词值域 / 解析 / 与 StatCapTable 六值单源派生 / 枚举对齐）；
    ///   B 区 语法链（TryValidatePayload 词表外硬拒、per-kind 放行、缺省零回归）；
    ///   C 区 lint 链（RParamValueInvalid 红 + 人话 + 合法值建议）；
    ///   D 区 预算链（归一化口径 A 逐值锁 188/250.2×10≈7.51 等；base=power 基线零变化）；
    ///   E 区 描述链（「护甲 × 3」人话；缺省旧文案零变化）；
    ///   F 区 StatResolver 求值（power 缺省 = SkillPower；六源直读快照）；
    ///   G 区 四链存在性源码锁（生产调用点 + 锚点，防「写了没人调」断环）。
    /// </summary>
    public sealed class StatSourceBaseTests
    {
        // ============================================================================================
        // A 区：词表单源
        // ============================================================================================

        [Fact]
        public void Vocabulary_SevenWords_ParseRoundTrip()
        {
            // 七词逐一解析 + 枚举 ↔ Wires 下标对齐（ToWire 往返）
            string[] wires = { "power", "armor", "block_power", "max_hp", "cur_hp", "spirit", "speed" };
            Assert.Equal(wires.Length, StatSourceVocabulary.Wires.Length);
            for (int i = 0; i < wires.Length; i++)
            {
                StatSourceKind kind;
                Assert.True(StatSourceVocabulary.TryParse(wires[i], out kind), wires[i] + " 应可解析");
                Assert.Equal(wires[i], StatSourceVocabulary.Wires[i]);
                Assert.Equal((StatSourceKind)i, kind);
                Assert.Equal(wires[i], StatSourceVocabulary.ToWire(kind));
            }
        }

        [Fact]
        public void Vocabulary_ParseIsCaseInsensitive_Trimmed()
        {
            StatSourceKind kind;
            Assert.True(StatSourceVocabulary.TryParse(" ARMOR ", out kind));
            Assert.Equal(StatSourceKind.Armor, kind);
            Assert.True(StatSourceVocabulary.TryParse("POWER", out kind));
            Assert.Equal(StatSourceKind.Power, kind);
        }

        [Fact]
        public void Vocabulary_UnknownWord_Rejected()
        {
            StatSourceKind kind;
            Assert.False(StatSourceVocabulary.TryParse("armour", out kind));
            Assert.False(StatSourceVocabulary.TryParse("block", out kind));
            Assert.False(StatSourceVocabulary.TryParse("hp", out kind));
            Assert.False(StatSourceVocabulary.TryParse("", out kind));   // 空 = 未设，不算合法词
            Assert.False(StatSourceVocabulary.TryParse(null, out kind));
        }

        [Fact]
        public void Vocabulary_Wires_DerivedFromStatCapTable_SingleSource()
        {
            // 六值单源派生锁：非 power 六词的 wire 字面量必须取 StatCapTable.Key* 常量（禁散写第二份）
            Assert.Equal(StatCapTable.KeyArmor, StatSourceVocabulary.Wires[(int)StatSourceKind.Armor]);
            Assert.Equal(StatCapTable.KeyBlockPower, StatSourceVocabulary.Wires[(int)StatSourceKind.BlockPower]);
            Assert.Equal(StatCapTable.KeyMaxHp, StatSourceVocabulary.Wires[(int)StatSourceKind.MaxHp]);
            Assert.Equal(StatCapTable.KeyCurHp, StatSourceVocabulary.Wires[(int)StatSourceKind.CurHp]);
            Assert.Equal(StatCapTable.KeySpirit, StatSourceVocabulary.Wires[(int)StatSourceKind.Spirit]);
            Assert.Equal(StatCapTable.KeySpeed, StatSourceVocabulary.Wires[(int)StatSourceKind.Speed]);
        }

        [Fact]
        public void Vocabulary_ParamKey_IsLiteralBase()
        {
            // 反向锁：键名常量漂移即红（语法/lint/预算/描述/运行时五链都吃这一个常量）
            Assert.Equal("base", StatSourceVocabulary.ParamKey);
            // 编辑器标签表 N19 不变量：白名单键必须有中文（降级后置的只是下拉控件，标签必须同步）
            Assert.Equal("属性源", SkillForgeFieldLabels.ParamKey(StatSourceVocabulary.ParamKey));
        }

        [Fact]
        public void Vocabulary_ParamRangeHint_DerivedFromWires_SingleSource()
        {
            // M1（双轴微补）：编辑器占位提示「属性源(power/armor/…)」必须从 Wires 现取拼接（禁手写七词副本）——
            // 词表加第 8 词时提示自动跟；手写副本回归则源码锁红（并连累行为锁对不上）。
            Assert.Equal("属性源(" + string.Join("/", StatSourceVocabulary.Wires) + ")",
                SkillForgeFieldLabels.ParamRangeHint(StatSourceVocabulary.ParamKey));
            Assert.Contains("armor", SkillForgeFieldLabels.ParamRangeHint(StatSourceVocabulary.ParamKey));
            Assert.Contains("speed", SkillForgeFieldLabels.ParamRangeHint(StatSourceVocabulary.ParamKey));

            string labels = ReadSource("src/Core/SkillForgeFieldLabels.cs");
            Assert.DoesNotContain("power/armor/block_power/max_hp/cur_hp/spirit/speed", labels);
            Assert.Contains("string.Join(\"/\", StatSourceVocabulary.Wires)", labels);
        }

        [Fact]
        public void Vocabulary_Labels_HumanNames()
        {
            Assert.Equal("武器伤害", StatSourceVocabulary.LabelOf(StatSourceKind.Power));
            Assert.Equal("护甲", StatSourceVocabulary.LabelOf(StatSourceKind.Armor));
            Assert.Equal("格挡值", StatSourceVocabulary.LabelOf(StatSourceKind.BlockPower));
            Assert.Equal("最大生命", StatSourceVocabulary.LabelOf(StatSourceKind.MaxHp));
            Assert.Equal("当前生命", StatSourceVocabulary.LabelOf(StatSourceKind.CurHp));
            Assert.Equal("魂力", StatSourceVocabulary.LabelOf(StatSourceKind.Spirit));
            Assert.Equal("移速", StatSourceVocabulary.LabelOf(StatSourceKind.Speed));
        }

        [Fact]
        public void Vocabulary_Choices_ListsAllSevenWordsWithLabels()
        {
            string choices = StatSourceVocabulary.Choices();
            Assert.Contains("power（武器伤害）", choices);
            Assert.Contains("armor（护甲）", choices);
            Assert.Contains("block_power（格挡值）", choices);
            Assert.Contains("max_hp（最大生命）", choices);
            Assert.Contains("cur_hp（当前生命）", choices);
            Assert.Contains("spirit（魂力）", choices);
            Assert.Contains("speed（移速）", choices);
        }

        // ============================================================================================
        // B 区：语法链（SkillParamRules.TryValidatePayload）
        // ============================================================================================

        [Fact]
        public void Syntax_DamageWithBaseArmor_Accepted()
        {
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(Payload("damage:scale=1.5,base=armor"), out error), error);
        }

        [Fact]
        public void Syntax_DotWithBaseSpirit_Accepted()
        {
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(Payload("dot:scale=0.5,duration=3,interval=1,base=spirit"), out error), error);
        }

        [Fact]
        public void Syntax_BaseOutsideVocabulary_HardRejected()
        {
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(Payload("damage:scale=1,base=armour"), out error));
            Assert.Contains("属性源词表", error);
        }

        [Fact]
        public void Syntax_BaseOnApplyBuff_RejectedByPerKindWhitelist()
        {
            // `base` 只在 damage/dot 放行；写在增益块上由 per-kind 白名单拒红（不是静默忽略）
            string error;
            Assert.False(SkillParamRules.TryValidatePayload(Payload("apply_buff:stat=damage_pct,value=1,base=armor"), out error));
            Assert.Contains("base", error);
        }

        [Fact]
        public void Syntax_BaseMissing_Accepted_ZeroRegression()
        {
            // 缺省 power = 官方锚点现状：不写 base 的存量定义照旧通过
            string error;
            Assert.True(SkillParamRules.TryValidatePayload(Payload("damage:scale=1.5"), out error), error);
            Assert.True(SkillParamRules.TryValidatePayload(Payload("dot:scale=1,duration=4"), out error), error);
        }

        // ============================================================================================
        // C 区：lint 链（RParamValueInvalid）
        // ============================================================================================

        [Fact]
        public void Lint_BaseInvalid_RedRParamValueInvalid_WithHumanTextAndChoices()
        {
            var report = SkillDefV3Lint.LintSingle(DefWithPayloadParams("base", "armour"));
            SkillDefLintIssue issue = report.Issues.FirstOrDefault(i => i.Code == SkillDefV3Lint.RParamValueInvalid);
            Assert.NotNull(issue);
            Assert.Equal(SkillDefLintSeverity.Red, issue.Severity);
            Assert.Contains("属性源", issue.Message);
            Assert.Contains("armor", issue.Suggestion);   // 建议里列出合法词表（Choices 单源）
            Assert.Contains("魂力", issue.Suggestion);
        }

        [Fact]
        public void Lint_BaseValid_NoRed()
        {
            var report = SkillDefV3Lint.LintSingle(DefWithPayloadParams("base", "armor"));
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueInvalid);
        }

        [Fact]
        public void Lint_BaseMissing_NoRed()
        {
            var report = SkillDefV3Lint.LintSingle(DefWithPayloadParams("scale", "1.5"));
            Assert.DoesNotContain(report.Issues, i => i.Code == SkillDefV3Lint.RParamValueInvalid);
        }

        // ============================================================================================
        // D 区：预算链（归一化口径 A，2026-12-02 尘拍板：BaseValue(base)=StatCap/PowerAnchor）
        // ============================================================================================

        [Fact]
        public void Budget_PowerBaseline_Unchanged()
        {
            var def = Def();
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).EffectCost, 3); // scale 1.5 的阶梯费率
        }

        [Fact]
        public void Budget_ExplicitPowerBase_Unchanged()
        {
            var def = Def();
            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "power";
            Assert.Equal(2f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Budget_NormalizedRatios_PerSourceLock()
        {
            // 积分片 a（H9）：归一化口径 A（BaseValue = StatCap/PowerAnchor）在积分引擎里**退役**——
            // damage 块只按 scale 的阶梯费率计价，不读属性源。表值本身仍由 A 区 Cap_* 锁住（不动）。
            var def = Def();
            def.Payloads[0].Params["scale"] = "1.5";
            float withArmor = SkillForgeBudget.Estimate(def).EffectCost;
            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "armor";
            float withSource = SkillForgeBudget.Estimate(def).EffectCost;
            Assert.Equal(withArmor, withSource, 3);

            string[] sources = { "armor", "block_power", "max_hp", "cur_hp", "spirit", "speed" };
            foreach (string source in sources)
            {
                var d = Def();
                d.Payloads[0].Params["scale"] = "1.5";
                d.Payloads[0].Params[StatSourceVocabulary.ParamKey] = source;
                Assert.Equal(withArmor, SkillForgeBudget.Estimate(d).EffectCost, 3);
            }
        }

        [Fact]
        public void Budget_DotBase_TicksTimesRatio()
        {
            // DoT 跳数口径保留：scale=1、duration=4、interval=1 → 总倍率 4 ×0.9 = 3.6 当量 ⇒ (3.6−1)×4 = 10.4 分（与属性源无关）
            var def = Def();
            def.Payloads[0] = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            def.Payloads[0].Params["scale"] = "1";
            def.Payloads[0].Params["duration"] = "4";
            def.Payloads[0].Params["interval"] = "1";
            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "spirit";
            Assert.Equal(10.4f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Budget_MixedPayloads_SumPerPayloadRatio()
        {
            // D24（推荐 B，2026-12-17）：damage 免费档改技能级只发一次 ⇒ 多块有效倍率合计后再走阶梯费率
            //（旧版每块独立计：1.5 ⇒ 2、0.5 ⇒ 0，合计 2；现 1.5+0.5 = 2.0 ⇒ (2−1)/0.5×2 = 4）。
            var def = Def();
            def.Payloads[0].Params["scale"] = "1.5";
            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "armor";
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[1].Params["scale"] = "0.5";
            Assert.Equal(4f, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        [Fact]
        public void Budget_UnknownBase_DefensivePowerEquivalent()
        {
            // 词表外 base（编辑器直构定义，语法层不可达）⇒ 积分引擎不读 base，天然不因畸形定义炸。
            var def = Def();
            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "armour";
            Assert.True(float.IsFinite(SkillForgeBudget.Estimate(def).EffectCost));
            Assert.Equal(SkillForgeBudget.Estimate(Def()).EffectCost, SkillForgeBudget.Estimate(def).EffectCost, 3);
        }

        // ============================================================================================
        // E 区：描述链（人话「护甲 × 3」类）
        // ============================================================================================

        [Fact]
        public void Description_Damage_ArmorBase_HumanText()
        {
            var def = Def();
            def.Payloads[0].Params["scale"] = "3";
            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "armor";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("护甲 × 3", desc);
            Assert.DoesNotContain("武器伤害", desc);
        }

        [Fact]
        public void Description_Dot_SpiritBase_HumanText()
        {
            var def = Def();
            def.Payloads[0] = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            def.Payloads[0].Params["scale"] = "0.5";
            def.Payloads[0].Params["interval"] = "2";
            def.Payloads[0].Params["duration"] = "4";
            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "spirit";
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("每 2 秒造成 魂力 × 0.5 伤害", desc);
        }

        [Fact]
        public void Description_BaseMissingOrPower_OldTextUnchanged()
        {
            var def = Def();   // scale=1.5, fire（无 base）
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("1.5×", desc);
            Assert.Contains("武器伤害", desc);
            Assert.DoesNotContain("× 伤害", desc);

            def.Payloads[0].Params[StatSourceVocabulary.ParamKey] = "power";
            Assert.Equal(desc, SkillForgeDescription.Generate(def));   // 显式 power 与缺省逐字相同
        }

        // ============================================================================================
        // F 区：StatResolver 求值
        // ============================================================================================

        private static StatSourceSnapshot Snap()
        {
            return new StatSourceSnapshot
            {
                Level = 50,
                RingsAbsorbed = 6,
                Armor = 88f,
                BlockPower = 124f,
                MaxHp = 350f,
                CurHp = 120f,
                Spirit = 240f,
                Speed = 13f
            };
        }

        [Fact]
        public void Resolver_PowerOrDefault_ReturnsSkillPower()
        {
            var snap = Snap();
            float power = SkillDamageCalculator.SkillPower(snap.Level, snap.RingsAbsorbed);
            Assert.Equal(power, StatResolver.Resolve("power", snap));
            Assert.Equal(power, StatResolver.Resolve("", snap));
            Assert.Equal(power, StatResolver.Resolve(null, snap));
            Assert.Equal(power, StatResolver.Resolve("armour", snap));   // 词表外（语法层已拒）防御回落 power
            Assert.Equal(power, StatResolver.Resolve(StatSourceKind.Power, snap));
        }

        [Fact]
        public void Resolver_SixSources_ReturnSnapshotFields()
        {
            var snap = Snap();
            Assert.Equal(snap.Armor, StatResolver.Resolve("armor", snap));
            Assert.Equal(snap.BlockPower, StatResolver.Resolve("block_power", snap));
            Assert.Equal(snap.MaxHp, StatResolver.Resolve("max_hp", snap));
            Assert.Equal(snap.CurHp, StatResolver.Resolve("cur_hp", snap));
            Assert.Equal(snap.Spirit, StatResolver.Resolve("spirit", snap));
            Assert.Equal(snap.Speed, StatResolver.Resolve("speed", snap));
        }

        [Fact]
        public void Resolver_NormalizedBaseValue_RatiosAndDefaults()
        {
            // 归一化口径 A：cap/锚点；power/空/词表外 → 1
            Assert.Equal(StatCapTable.Armor / StatCapTable.PowerAnchor, StatResolver.NormalizedBaseValue("armor"));
            Assert.Equal(StatCapTable.BlockPower / StatCapTable.PowerAnchor, StatResolver.NormalizedBaseValue("block_power"));
            Assert.Equal(StatCapTable.MaxHp / StatCapTable.PowerAnchor, StatResolver.NormalizedBaseValue("max_hp"));
            Assert.Equal(StatCapTable.CurHp / StatCapTable.PowerAnchor, StatResolver.NormalizedBaseValue("cur_hp"));
            Assert.Equal(StatCapTable.Spirit / StatCapTable.PowerAnchor, StatResolver.NormalizedBaseValue("spirit"));
            Assert.Equal(StatCapTable.Speed / StatCapTable.PowerAnchor, StatResolver.NormalizedBaseValue("speed"));
            Assert.Equal(1f, StatResolver.NormalizedBaseValue("power"));
            Assert.Equal(1f, StatResolver.NormalizedBaseValue(""));
            Assert.Equal(1f, StatResolver.NormalizedBaseValue(null));
            Assert.Equal(1f, StatResolver.NormalizedBaseValue("armour"));
        }

        // ============================================================================================
        // G 区：四链存在性锁（生产调用点 + 锚点；防「写了没人调」断环）
        // ============================================================================================

        [Fact]
        public void FourChains_PresenceLock_SyntaxAndVocabulary()
        {
            string vocab = ReadSource("src/Core/StatSourceVocabulary.cs");
            Assert.Contains("public const string ParamKey = \"base\";", vocab);
            Assert.Contains("public static float NormalizedBaseValue", vocab);

            string enums = ReadSource("src/Core/SkillV2Enums.cs");
            Assert.Contains("CheckStatBase", enums);
            // 语法层四处落点：全局白名单 / 符号键排除 / damage per-kind / dot per-kind + 校验函数内读词表
            Assert.True(Count(enums, "StatSourceVocabulary.ParamKey") >= 5,
                "SkillV2Enums.cs 里 StatSourceVocabulary.ParamKey 消费点不应少于 5 处");
            Assert.Contains("StatSourceVocabulary.Choices()", enums);
        }

        [Fact]
        public void FourChains_PresenceLock_Lint()
        {
            string lint = ReadSource("src/Core/SkillDefV3Lint.cs");
            Assert.Contains("public const string RParamValueInvalid = \"param_value_invalid\";", lint);
            Assert.Contains("StatSourceVocabulary.TryParse(v, out StatSourceKind statSourceKind)", lint);
            Assert.Contains("StatSourceVocabulary.Choices()", lint);
        }

        [Fact]
        public void FourChains_PresenceLock_Budget()
        {
            // 翻面：积分引擎**不消费**归一化（BaseValue 通道退役），门面也不得再引用它。
            string budget = ReadSource("src/Core/SkillForgeBudget.cs");
            Assert.DoesNotContain("NormalizedBaseValue", budget);
            // 归一化口径本身仍在（属性表面板/文档消费），只是不再进计价：
            Assert.True(Count(ReadSource("src/Core/StatSourceVocabulary.cs"), "NormalizedBaseValue") >= 1);
        }

        [Fact]
        public void FourChains_PresenceLock_Description()
        {
            string desc = ReadSource("src/Core/SkillForgeDescription.cs");
            Assert.Contains("TryGetStatBaseLabel", desc);
            Assert.Contains("StatSourceVocabulary.LabelOf(kind)", desc);
        }

        [Fact]
        public void FourChains_PresenceLock_Runtime()
        {
            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("ApplyStatBaseRatio", executor);
            Assert.Contains("BuildStatSnapshot", executor);
            // 两处生产调用点：直击（ExecuteDamage）/ DoT（ExecuteDot）
            // 片 B6-b（乙案）：反击算式已搬去受击投送（`SkillReactiveDelivery` → ExecutePayloads 的 ExecuteDamage），
            // `ApplyReactiveWindow` 不再算 counterDmg（账本不写 CounterAttack，防双倍）⇒ 计数 3 → 2（g6/m7）。
            Assert.True(Count(executor, "ApplyStatBaseRatio(ctx, p, coeff)") >= 2,
                "SkillPayloadExecutor.cs 里 ApplyStatBaseRatio 调用点不应少于 2 处（直击 + DoT）");
            Assert.Contains("StatResolver.Resolve(kind, BuildStatSnapshot(ctx))", executor);
        }

        // ============================================================================================
        // H 区：计划编译链（base 键进 RawParams，运行时消费有据）
        // ============================================================================================

        [Fact]
        public void Plan_DamageWithBase_CompilesAndRawParamsCarryBase()
        {
            var row = Row(SkillTargeting.EnemyCircleSelf, "radius=5",
                SkillDelivery.Instant, "",
                "damage:scale=1.5,base=armor");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            PayloadPlan p = FindPayload(plan, SkillPayloadKind.Damage);
            Assert.Equal("armor", p.RawParams.GetRaw(StatSourceVocabulary.ParamKey));
        }

        [Fact]
        public void Plan_BaseOutsideVocabulary_CompileRejected()
        {
            var row = Row(SkillTargeting.EnemyCircleSelf, "radius=5",
                SkillDelivery.Instant, "",
                "damage:scale=1.5,base=armour");
            SkillPrimitivePlan plan;
            string error;
            Assert.False(SkillPrimitivePlan.TryCompile(row, out plan, out error));
            Assert.Contains("属性源词表", error);
        }

        // ============================================================================================
        // helpers
        // ============================================================================================

        private static SkillDefV3 Def()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            def.Payloads[0].Params["type"] = "fire";
            return def;
        }

        private static SkillDefV3 DefWithPayloadParams(params string[] keyValues)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_BASE",
                WuhunId = "W01",
                Name = "属性源链校验",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            for (int i = 0; i + 1 < keyValues.Length; i += 2)
            {
                payload.Params[keyValues[i]] = keyValues[i + 1];
            }
            def.Payloads.Add(payload);
            return def;
        }

        private static SkillPayloadSpec Payload(string raw)
        {
            List<SkillPayloadSpec> list;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(raw, out list, out error), raw + " → " + error);
            Assert.Single(list);
            return list[0];
        }

        private static ActiveSkillRowV2 Row(
            SkillTargeting targeting,
            string targetParams,
            SkillDelivery delivery,
            string deliveryParams,
            string payloadRaw)
        {
            List<SkillPayloadSpec> payloads;
            string error;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloadRaw, out payloads, out error), error);

            SkillParamMap tp;
            SkillParamMap dp;
            Assert.True(SkillParamSyntax.TryParseParamMap(targetParams, out tp, out error), error);
            Assert.True(SkillParamSyntax.TryParseParamMap(deliveryParams, out dp, out error), error);

            return new ActiveSkillRowV2
            {
                SkillId = "CUST_BASE",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "属性源",
                School = "强攻",
                Targeting = targeting,
                TargetParams = tp,
                Delivery = delivery,
                DeliveryParams = dp,
                Payloads = payloads
            };
        }

        private static PayloadPlan FindPayload(SkillPrimitivePlan plan, SkillPayloadKind kind)
        {
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                if (plan.Payloads[i].Kind == kind) return plan.Payloads[i];
            }
            Assert.Fail("计划里找不到 payload 种类 " + kind);
            return null;
        }

        private static int Count(string haystack, string needle)
        {
            int n = 0;
            int at = 0;
            while ((at = haystack.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                n++;
                at += needle.Length;
            }
            return n;
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            // M2：统一先剔注释（仓库先例 tests/ShieldBarHudLockTests.cs），锁断言只看代码本体——
            // 注释里写着同样字样会误命中计数锁。
            return StripComments(new UTF8Encoding(false).GetString(File.ReadAllBytes(path)));
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串/char 字面量原文保留。</summary>
        private static string StripComments(string text)
        {
            return SourceLockKit.StripComments(text);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
