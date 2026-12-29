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
    /// M8-09 实体面（召唤 / 护盾 / 领域）xUnit：
    ///  G1 四链矩阵逐键断言（SkillV2Enums 白名单 → per-kind 放行 → 解析 → 种子/真下拉/中文）；
    ///  G2 缺省 = 旧行为（未声明任何 09 键时解析结果与运行时缺省逐字段等于基线）；
    ///  G3 排布纯函数（count 恒等 / 环绕均匀 / 横列等距 / 随机可复现）；
    ///  G4 领域判定（覆盖 / ICD）与护盾生命周期（破盾 / 溢出转盾 / 刷新语义）；
    ///  G5 summon 效果块词表与 lint 值域红。
    /// </summary>
    public sealed class SkillEntityParamsTests
    {
        // ---------------- 工具 ----------------

        private static SkillParamMap Map(params string[] pairs)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            var raw = new List<string>(pairs.Length);
            for (int i = 0; i + 1 < pairs.Length; i += 2)
            {
                dict[pairs[i]] = pairs[i + 1];
                raw.Add(pairs[i] + "=" + pairs[i + 1]);
            }
            return SkillParamMap.FromDictionary(dict, string.Join("&", raw));
        }

        // ============================================================================================
        // G1 四链①：全局白名单登记（每个 09 键都必须在 PayloadParamKeys 里，否则 lint 直接当未知键）
        // ============================================================================================

        [Fact]
        public void FourChain_EveryEntityKeyIsWhitelisted()
        {
            foreach (string key in SkillEntityParamKeys.All)
            {
                Assert.Contains(key, SkillParamRules.PayloadParamKeys);
                Assert.True(SkillEntityParamKeys.IsEntityKey(key), key);
            }
            // R3a2：五键（field_tag/field_finisher/shatter/shatter_radius/overflow）随机制删 ⇒ 只剩三键实体面
            Assert.Equal(new[] { "formation", "refresh", "unit" }, SkillEntityParamKeys.All);
        }

        [Fact]
        public void FourChain_SymbolicAndFlagPartitionIsDisjoint()
        {
            // 四口径互斥：符号键与开关键不得重叠（重叠会让校验走错分支却不报错）
            foreach (string key in SkillEntityParamKeys.Symbolic)
            {
                Assert.False(SkillEntityParamKeys.IsFlagKey(key), key + " 同时被符号/开关两族认领");
                Assert.True(SkillEntityParamKeys.IsSymbolicKey(key), key);
            }
            foreach (string key in SkillEntityParamKeys.Flags)
            {
                Assert.True(SkillEntityParamKeys.IsFlagKey(key), key);
                Assert.True(SkillParamRules.IsFlagParamKey(key), key + " 未进 IsFlagParamKey 单一真源");
                Assert.False(SkillParamRules.IsNumericParamKey(key), key + " 开关键不该是数值键");
            }
            // 数值键：shatter/shatter_radius
            // ParamRules 的四口径自检必须仍然为空
            Assert.Empty(SkillParamRules.SelfCheck());
        }

        // ============================================================================================
        // G1 四链②：per-kind 放行（写错种类必须被拒；旧键不得被新 kind 抢走语义）
        // ============================================================================================

        [Theory]
        [InlineData("summon", SkillEntityParamKeys.Formation)]
        [InlineData("summon", "count")]
        [InlineData("summon", "duration")]
        [InlineData("summon", "scale")]
        [InlineData("summon", "radius")]
        [InlineData("apply_buff", SkillEntityParamKeys.Refresh)]
        public void FourChain_PerKindAllowsKey(string kindWire, string key)
        {
            SkillPayloadKind kind;
            Assert.True(SkillV2Enums.TryParsePayloadKind(kindWire, out kind), kindWire);
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(kind, key), kindWire + " 应消费 " + key);
        }

        [Theory]
        [InlineData("damage", SkillEntityParamKeys.Formation)]
        [InlineData("damage", SkillEntityParamKeys.Refresh)]
        public void FourChain_PerKindRejectsForeignKey(string kindWire, string key)
        {
            SkillPayloadKind kind;
            if (!SkillV2Enums.TryParsePayloadKind(kindWire, out kind)) return; // 非法线名由词表层单独拒绝
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(kind, key), kindWire + " 不该消费 " + key);
        }

        [Fact]
        public void FourChain_SummonKindRoundTripsWire()
        {
            Assert.Contains("summon", SkillV2Enums.PayloadKindNames);
            SkillPayloadKind kind;
            Assert.True(SkillV2Enums.TryParsePayloadKind("summon", out kind));
            Assert.Equal(SkillPayloadKind.Summon, kind);
            Assert.Equal("summon", SkillV2Enums.ToWire(SkillPayloadKind.Summon));
            Assert.Equal("召唤", SkillForgeFieldLabels.PayloadKind("summon"));
        }

        [Fact]
        public void FourChain_SummonPayloadCompilesToInstantPlan()
        {
            // delivery=instant 的 payloads 里带 summon 块必须能编译（instant 只拒 delivery_params，不拒 payload）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.Self, "", SkillDelivery.Instant, "",
                    "summon:count=2,duration=8,scale=1.2,formation=circle,radius=2"),
                out plan, out error), error);
            Assert.NotNull(plan);
            Assert.Single(plan.Payloads);
            Assert.Equal(SkillPayloadKind.Summon, plan.Payloads[0].Kind);
        }

        // ============================================================================================
        // G1 四链③：解析（缺省 = 旧行为；显式值 = 按钳制收敛）
        // ============================================================================================

        [Fact]
        public void Parse_SummonDefaultsMatchLegacyBehaviour()
        {
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(SkillParamMap.Empty, out p, out error), error);
            Assert.True(p.IsDefault);
            Assert.Equal(1, p.EffectiveCount);                                        // 旧行为：一次只出 1 只
            Assert.Equal(BossMechanicRules.DefaultSummonTtlSeconds, p.EffectiveLifetime); // 旧行为：7s
            Assert.Equal(1f, p.EffectiveScale);                                      // 旧行为：原尺寸
            Assert.Equal(SkillFormationMode.Single, p.Formation);                    // 旧行为：单体
        }

        [Fact]
        public void Parse_SummonExplicitValues()
        {
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(
                Map("count", "5", "duration", "6.5", "scale", "1.4", "radius", "3", "formation", "line"),
                out p, out error), error);
            Assert.Equal(5, p.EffectiveCount);
            Assert.Equal(6.5f, p.EffectiveLifetime);
            Assert.Equal(1.4f, p.EffectiveScale);
            Assert.Equal(3f, p.EffectiveSpread);
            Assert.Equal(SkillFormationMode.Line, p.Formation);
        }

        [Fact]
        public void Parse_SummonClampsToLegacyCaps()
        {
            SummonParams p;
            string error;
            // 数量 99 → 同屏上限 5；存续 100 → 8s；尺寸 9 → 2.0
            Assert.True(SummonParams.TryParse(Map("count", "99", "duration", "100", "scale", "9"), out p, out error), error);
            Assert.Equal(BossMechanicRules.MaxSummonCap, p.EffectiveCount);
            Assert.Equal(BossMechanicRules.MaxSummonTtlSeconds, p.EffectiveLifetime);
            Assert.Equal(SkillEntityParamKeys.MaxSummonScale, p.EffectiveScale);
        }

        // ============================================================================================
        // 片 3a（2026-12-09 待办#20）：工坊 TTL 拆闸——新出口 EffectiveLifetimeWorkshop（6~30）
        // 上面三组（缺省/显式/Boss 尺）**一律保留不动**：它们锁的就是 Boss 尺，EffectiveLifetime 本体不动仍真。
        // ============================================================================================

        [Fact]
        public void Parse_SummonWorkshopLifetime_UsesWorkshopCaps()
        {
            SummonParams p;
            string error;

            // 100 → 工坊上限 30（Boss 尺仍是 8）
            Assert.True(SummonParams.TryParse(Map("duration", "100"), out p, out error), error);
            Assert.Equal(BossMechanicRules.MaxSummonTtlWorkshopSeconds, p.EffectiveLifetimeWorkshop);
            Assert.Equal(BossMechanicRules.MaxSummonTtlSeconds, p.EffectiveLifetime);

            // 35 → 仍被压到 30（上限，不是「差不多就行」）
            Assert.True(SummonParams.TryParse(Map("duration", "35"), out p, out error), error);
            Assert.Equal(BossMechanicRules.MaxSummonTtlWorkshopSeconds, p.EffectiveLifetimeWorkshop);

            // 0 → 非法/未配置回落默认 7
            Assert.True(SummonParams.TryParse(Map("duration", "0"), out p, out error), error);
            Assert.Equal(BossMechanicRules.DefaultSummonTtlSeconds, p.EffectiveLifetimeWorkshop);

            // 6.5 → 域内原值透传（两个出口同值）
            Assert.True(SummonParams.TryParse(Map("duration", "6.5"), out p, out error), error);
            Assert.Equal(6.5f, p.EffectiveLifetimeWorkshop);
            Assert.Equal(6.5f, p.EffectiveLifetime);
        }

        [Fact]
        public void WorkshopLifetimeCap_IsThirty_AndBossCapUnchanged()
        {
            // 拍板值点锁：工坊 6~30 / Boss 6~8（分域，下限共用）
            Assert.Equal(30f, BossMechanicRules.MaxSummonTtlWorkshopSeconds, 3);
            Assert.Equal(8f, BossMechanicRules.MaxSummonTtlSeconds, 3);
            Assert.Equal(6f, BossMechanicRules.MinSummonTtlSeconds, 3);
        }

        [Fact]
        public void Parse_SummonUnit_DefaultsToPhantom_WhenAbsentOrEmpty()
        {
            // m13：`unit` 不写 / 写空串 = 未设 = 原幻影路径（存量技能与 Boss 的 S02/B15/B20 零回归）
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(SkillParamMap.Empty, out p, out error), error);
            Assert.False(p.HasUnit);
            Assert.Equal("", p.Unit);
            Assert.Equal("", p.UnitRaw);

            Assert.True(SummonParams.TryParse(Map(SkillEntityParamKeys.Unit, ""), out p, out error), error);
            Assert.False(p.HasUnit);
            Assert.Equal("", p.Unit);
        }

        [Theory]
        [InlineData("blob", "Blob")]
        [InlineData("seeker", "Seeker")]
        [InlineData("charred_melee_fader", "Charred_Melee_Fader")]
        [InlineData("charred_archer_fader", "Charred_Archer_Fader")]
        [InlineData("Charred_Melee_Fader", "Charred_Melee_Fader")]   // 大小写不敏感（编辑器路径允许精确名）
        [InlineData("软泥", "Blob")]
        public void Parse_SummonUnit_NormalizesToExactPrefabName(string wire, string expectedPrefab)
        {
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(Map(SkillEntityParamKeys.Unit, wire), out p, out error), error);
            Assert.True(p.HasUnit);
            Assert.Equal(expectedPrefab, p.Unit);
            Assert.Equal(wire, p.UnitRaw);
            Assert.False(p.IsDefault);
        }

        [Fact]
        public void Parse_SummonUnit_IllegalValueReportsError_ButKeepsStructuralParams()
        {
            // 尘裁决 ⑦：非法 unit = 打警告 + 回落幻影，**不整块放弃**。
            // 两条同时成立：① 本函数报错（error 非空 + false，与 formation 同款）；
            //              ② count/duration 这些结构参数仍随 parsed 返回（调用方不会被退化成「1 只 7 秒」）。
            SummonParams p;
            string error;
            bool ok = SummonParams.TryParse(
                Map("count", "3", "duration", "8", SkillEntityParamKeys.Unit, "troll"), out p, out error);
            Assert.False(ok);
            Assert.Contains("unit", error);
            Assert.Contains("troll", error);
            Assert.False(p.HasUnit);              // 真单位维度回落幻影
            Assert.Equal("troll", p.UnitRaw);     // 但原始输入留底，运行时据此打警告
            Assert.Equal(3, p.EffectiveCount);    // 结构参数不丢
            Assert.Equal(8f, p.EffectiveLifetime);
        }

        [Fact]
        public void FourChain_UnitKeyIsThreeLayerWhitelisted()
        {
            // 三层白名单同源：全局键 + per-kind 放行 + 符号键族（→ 语法层符号豁免 / 空值豁免 / lint 值域红全自动）
            Assert.Contains(SkillEntityParamKeys.Unit, SkillParamRules.PayloadParamKeys);
            Assert.True(SkillEntityParamKeys.IsEntityKey(SkillEntityParamKeys.Unit));
            Assert.True(SkillEntityParamKeys.IsSymbolicKey(SkillEntityParamKeys.Unit));
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Summon, SkillEntityParamKeys.Unit));
            // 别的 kind 不吃 unit（写了会被 per-kind 白名单拒红）
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.Damage, SkillEntityParamKeys.Unit));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.ApplyBuff, SkillEntityParamKeys.Unit));
            // 空串 = 未设（lint 空值豁免 + 语法层允许 `unit=`）
            Assert.True(SkillParamRules.AllowsEmptyValueAsUnset(SkillEntityParamKeys.Unit));
            // 空串 = 未设 = 幻影，不是错；非法值 = 红
            string error;
            string hint;
            Assert.True(SkillEntityParamKeys.TryValidateSymbolicValue(SkillEntityParamKeys.Unit, "", out error, out hint));
            Assert.True(SkillEntityParamKeys.TryValidateSymbolicValue(SkillEntityParamKeys.Unit, "seeker", out error, out hint));
            Assert.False(SkillEntityParamKeys.TryValidateSymbolicValue(SkillEntityParamKeys.Unit, "troll", out error, out hint));
            Assert.Contains("不在真单位怪池内", error);
            Assert.Contains("共 5 种", hint);
        }

        [Fact]
        public void Lint_SummonUnitIllegalValue_IsRedSymbol()
        {
            var def = DefWithDelivery(SkillDelivery.Instant,
                ("count", "2"), (SkillEntityParamKeys.Unit, "troll"));
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);
        }

        [Fact]
        public void Lint_SummonUnitLegalValue_IsClean()
        {
            var def = DefWithDelivery(SkillDelivery.Instant,
                ("count", "2"), (SkillEntityParamKeys.Unit, "charred_melee_fader"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueSymbol);
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.RParamValueEmpty);
        }

        [Fact]
        public void Lint_SummonUnitWithScale_IsYellow()
        {
            // 尘裁决 ⑧：真单位忽略 scale —— 写了不报错（能存）但必须黄字说清楚
            var def = SummonDef(("count", "2"), (SkillEntityParamKeys.Unit, "seeker"), ("scale", "1.5"));
            Assert.Contains(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YSummonScaleIgnored);
        }

        [Fact]
        public void Lint_PhantomSummonWithScale_IsNotYellow()
        {
            // 无 unit（原幻影路径）时 scale 真生效，不得黄
            var def = SummonDef(("count", "2"), ("scale", "1.5"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YSummonScaleIgnored);
        }

        [Fact]
        public void Lint_SummonUnitAlone_IsUntouchedByScaleRule()
        {
            // 只写 unit 不写 scale → 不得出尺度黄字
            var def = SummonDef((SkillEntityParamKeys.Unit, "blob"));
            Assert.DoesNotContain(SkillDefV3Lint.LintSingle(def).Issues,
                i => i.Code == SkillDefV3Lint.YSummonScaleIgnored);
        }

        /// <summary>m13：造一条「只有一个人 summon 效果块」的干净技能（lint 只看该块）。</summary>
        private static SkillDefV3 SummonDef(params (string k, string v)[] payloadPairs)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_M13_LINT",
                WuhunId = "W01",
                School = "强攻",
                Name = "召真单位",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            foreach (var kv in payloadPairs) payload.Params[kv.k] = kv.v;
            def.Payloads.Add(payload);
            return def;
        }

        [Fact]
        public void Describe_SummonWithUnit_SpeaksRealUnit()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_M13_DESC_UNIT",
                WuhunId = "W01",
                School = "强攻",
                Name = "召真单位",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            payload.Params["count"] = "2";
            payload.Params[SkillEntityParamKeys.Unit] = "charred_melee_fader";
            payload.Params["scale"] = "1.5";   // 真单位忽略 scale：描述不得写体型
            def.Payloads.Add(payload);

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("召唤 2 只真单位（灰烬战士）", desc);
            Assert.DoesNotContain("灵体", desc);
            Assert.DoesNotContain("体型", desc);
        }

        [Fact]
        public void Parse_ShieldDefaultsAreLegacy()
        {
            // R3a2：`shatter` / `shatter_radius` / `field_tag` / `field_finisher` 四键机制已删 ⇒
            // 护盾参数包只剩 refresh / shield_max_cap 两枚，缺省态 = 旧行为。
            ShieldParams s;
            string error;
            Assert.True(ShieldParams.TryParse(SkillParamMap.Empty, out s, out error), error);
            Assert.True(s.IsDefault);
            Assert.Equal(ShieldRefreshMode.Add, s.RefreshMode);
            Assert.Equal(0f, s.EffectiveShieldMaxCapPct);
        }

        [Fact]
        public void Parse_RejectsBadFormationAndRefresh()
        {
            string error;
            string hint;
            Assert.False(SkillEntityParamKeys.TryValidateSymbolicValue(SkillEntityParamKeys.Formation, "spiral", out error, out hint));
            Assert.Contains("single", hint);
            Assert.False(SkillEntityParamKeys.TryValidateSymbolicValue(SkillEntityParamKeys.Refresh, "stack", out error, out hint));
            Assert.Contains("add", hint);
        }

        // ============================================================================================
        // G1 四链④：种子 / 真下拉 / 中文（编辑器侧）
        // ============================================================================================

        [Fact]
        public void FourChain_SeedsMatchRuntimeDefaults()
        {
            var seeds = SkillForgeEditing.SeedPayloadEntityDefaults();
            Assert.Equal("single", seeds[SkillEntityParamKeys.Formation]);
            Assert.Equal("add", seeds[SkillEntityParamKeys.Refresh]);
            // R3a2：field_finisher / overflow / field_tag / shatter / shatter_radius 五键机制已删，
            // 种子表里不应再出现它们（连「不落键」这条口径也随键消失）。
            Assert.False(seeds.ContainsKey("field_finisher"));
            Assert.False(seeds.ContainsKey("overflow"));
            Assert.False(seeds.ContainsKey("field_tag"));
            Assert.False(seeds.ContainsKey("shatter"));

            // 种子值必须真的解析成旧行为
            SummonParams summon;
            string error;
            Assert.True(SummonParams.TryParse(Map(SkillEntityParamKeys.Formation, seeds[SkillEntityParamKeys.Formation]), out summon, out error), error);
            Assert.Equal(SkillFormationMode.Single, summon.Formation);

            ShieldParams shield;
            Assert.True(ShieldParams.TryParse(Map(SkillEntityParamKeys.Refresh, seeds[SkillEntityParamKeys.Refresh]), out shield, out error), error);
            Assert.Equal(ShieldRefreshMode.Add, shield.RefreshMode);

            Assert.Equal(3, SkillForgeEditing.SeedPayloadEntityKeys().Count);   // R3a2：formation/refresh/unit
        }

        [Fact]
        public void FourChain_DropdownOptionsComeFromSingleVocabulary()
        {
            Assert.Equal(SkillFormationVocabulary.Names, SkillForgeEditing.ParamEnumOptions(SkillEntityParamKeys.Formation));
            Assert.Equal(SkillShieldRefreshVocabulary.Names, SkillForgeEditing.ParamEnumOptions(SkillEntityParamKeys.Refresh));
            Assert.Equal(SkillFormationVocabulary.Names, SkillEntityParamKeys.EnumOptionsFor(SkillEntityParamKeys.Formation));
            Assert.Null(SkillEntityParamKeys.EnumOptionsFor("field_tag"));
            // m13：unit 真下拉 = catalog ParamOptions（首项空串 = 幻影），编辑器与实体键走同一张表
            // 片 3a（2026-12-09 待办#19 裁决痕迹）：**分域翻面**——工坊视图（载荷行传 kind=Summon，单参等价 null）
            // 排掉空串哨兵（与红码 summon_unit_required 同口径）；数据层选项 EnumOptionsFor 仍含哨兵（schema 包/解析层旧语义不动）。
            Assert.Equal(SkillSummonUnitCatalog.WorkshopParamOptions, SkillForgeEditing.ParamEnumOptions(SkillEntityParamKeys.Unit));
            Assert.DoesNotContain(SkillSummonUnitCatalog.UnsetOption, SkillForgeEditing.ParamEnumOptions(SkillEntityParamKeys.Unit));
            Assert.Equal(SkillSummonUnitCatalog.WorkshopParamOptions,
                SkillForgeEditing.ParamEnumOptions(SkillEntityParamKeys.Unit, SkillPayloadKind.Summon));
            Assert.Equal(SkillSummonUnitCatalog.ParamOptions, SkillEntityParamKeys.EnumOptionsFor(SkillEntityParamKeys.Unit));
        }

        [Fact]
        public void FourChain_EveryDropdownValueHasChineseText()
        {
            foreach (string key in new[] { SkillEntityParamKeys.Formation, SkillEntityParamKeys.Refresh })
            {
                var options = SkillForgeEditing.ParamEnumOptions(key);
                Assert.NotNull(options);
                for (int i = 0; i < options.Count; i++)
                {
                    string zh = SkillForgeFieldLabels.ParamValue(key, options[i]);
                    Assert.False(string.IsNullOrEmpty(zh), key + "=" + options[i]);
                    Assert.NotEqual(options[i], zh); // 有中文就必然与 wire 不同
                }
            }
        }

        // ============================================================================================
        // W1 A2：payload 添加行种子预填接线（两族种子合一入口 + 落键面正反锁）
        // 面板渲染不可 xUnit 直测，锁分三层：①Core 单源返回面（哪 kind/键有种子、值是什么）
        // ②按面板加行路径真写入 payload 字典后键集**恰好**等于应有键（含「不该落的键一个都不许出现」）
        // ③面板源码锁（BuffSemanticsPlanSourceTests.SeedValue_PanelPrefillsAddRowFromSingleSource）钉
        //   「显示值与提交值同源」，禁 UI 层写第二份缺省。
        // ============================================================================================

        [Fact]
        public void SeedAddRow_EntityDefaults_ByKind()
        {
            // summon：formation 是本 kind 唯一实体种子
            Assert.Equal("single", SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.Summon, SkillEntityParamKeys.Formation));
            // R3a2：field_finisher / overflow 键已删，per-kind 表里没有它们 ⇒ 任何 kind 都不预填
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.Summon, "field_finisher"));
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.Summon, "overflow"));
            // apply_buff：refresh=add（护盾刷新语义）
            Assert.Equal("add", SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.ApplyBuff, SkillEntityParamKeys.Refresh));
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.ApplyBuff, "field_finisher"));
            // heal_resource：overflow / refresh 两键都已摘出（R3a2：heal 只留 amount/ratio/resource/radius/zone_duration）
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.HealResource, "overflow"));
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.HealResource, SkillEntityParamKeys.Refresh));
            // 语义面：R3a2 后只剩 mark，其正确种子是「不落键」
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.ApplyBuff, "immune_window"));
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.Dot, "first_tick_delay"));
            // 种子值必须真的解析成旧行为（不是随手写个占位串）
            SummonParams summon;
            string error;
            Assert.True(SummonParams.TryParse(Map(SkillEntityParamKeys.Formation, "single"), out summon, out error), error);
            Assert.Equal(SkillFormationMode.Single, summon.Formation);
            ShieldParams shield;
            Assert.True(ShieldParams.TryParse(Map(SkillEntityParamKeys.Refresh, "add"), out shield, out error), error);
            Assert.Equal(ShieldRefreshMode.Add, shield.RefreshMode);
        }

        [Fact]
        public void SeedAddRow_UnenabledKeys_NeverSeeded()
        {
            // 「未启用」键的正确种子就是「不落键」：任何占位串都会把「未启用」变成「启用」
            // （unit 落串＝幻影变真单位）。R3a2 后 field_tag/shatter/shatter_radius 三键机制已删，
            // 它们连键都不存在 ⇒ 这里只锁仍存活的 unit 与 mark。
            foreach (SkillPayloadKind kind in new[]
                     { SkillPayloadKind.Summon, SkillPayloadKind.ApplyBuff, SkillPayloadKind.ApplyDebuff,
                       SkillPayloadKind.HealResource, SkillPayloadKind.Damage, SkillPayloadKind.TeleportTargets })
            {
                Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(kind, SkillEntityParamKeys.Unit));
            }
            // 语义面：唯一存活键 mark 的正确种子是「不落键」
            Assert.Null(SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.ApplyDebuff, "mark"));
        }

        [Theory]
        [InlineData(SkillPayloadKind.Summon, "formation")]
        [InlineData(SkillPayloadKind.ApplyBuff, "refresh")]
        [InlineData(SkillPayloadKind.HealResource, "")]
        public void SeedAddRow_AddPath_LandsExactlySeededKeys(SkillPayloadKind kind, string expectedCsv)
        {
            // 独立期望（不拿被测函数算期望）：三类 kind 的「有种子键」名单逐键手写。
            var expected = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in expectedCsv.Split(','))
            {
                if (key.Length == 0) continue;
                expected.Add(key);
            }

            // 复刻面板加行：候选键集与下拉同源（PayloadParamKeyCandidates(kind)），值取种子；
            // 空参数块的 payload 上逐条提交 → 字典键集必须恰好等于期望集
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_SEED_A2" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = kind });
            var candidates = SkillForgeEditing.PayloadParamKeyCandidates(kind);
            int added = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                string seed = SkillForgeEditing.SeedPayloadAddRowValue(kind, candidates[i]);
                if (seed == null) continue; // 无种子 = 面板保持空 = 不落键
                Assert.Equal(SkillForgeEditing.ParamDictAddResult.Added, SkillForgeEditing.TryAddPayloadParam(def, 0, candidates[i], seed));
                added++;
            }
            Assert.Equal(expected.Count, added);
            var actual = new HashSet<string>(SkillForgeEditing.GetPayloadParamKeys(def, 0), StringComparer.Ordinal);
            Assert.Equal(expected, actual);
            // 反向：未启用键绝不在字典里（把「未启用」写成「启用」＝静默改行为）。
            // R3a2 后 field_tag/shatter/shatter_radius 键已删，只剩 unit 这条「未启用」哨兵。
            Assert.DoesNotContain("field_tag", actual);
            Assert.DoesNotContain("shatter", actual);
            Assert.DoesNotContain(SkillEntityParamKeys.Unit, actual);
        }

        [Fact]
        public void SeedAddRow_EnumEffectiveValue_PickedWinsOverSeed()
        {
            // 面板枚举键的「显示值」与「提交值」共用这个单源判定：手选优先，未手选才落种子。
            Assert.Equal("circle", SkillForgeEditing.AddRowEnumValue("circle", SkillPayloadKind.Summon, SkillEntityParamKeys.Formation));
            Assert.Equal("single", SkillForgeEditing.AddRowEnumValue(null, SkillPayloadKind.Summon, SkillEntityParamKeys.Formation));
            Assert.Equal("single", SkillForgeEditing.AddRowEnumValue("", SkillPayloadKind.Summon, SkillEntityParamKeys.Formation));
            // R3a2：heal 不再消费 refresh ⇒ 无种子（返回空串 = 不编值）
            Assert.Equal("", SkillForgeEditing.AddRowEnumValue(null, SkillPayloadKind.HealResource, SkillEntityParamKeys.Refresh));
            // 无种子键（unit 空串=幻影）与不消费键：返回空串 → 提交被拒（不编值）
            Assert.Equal("", SkillForgeEditing.AddRowEnumValue(null, SkillPayloadKind.Summon, SkillEntityParamKeys.Unit));
            Assert.Equal("", SkillForgeEditing.AddRowEnumValue(null, SkillPayloadKind.Damage, SkillEntityParamKeys.Formation));
            // 玩家手选对该 kind 不消费的值也原样返回（值域拦在 lint / per-kind 放行，UI 不静默改写）
            Assert.Equal("circle", SkillForgeEditing.AddRowEnumValue("circle", SkillPayloadKind.Damage, SkillEntityParamKeys.Formation));
        }

        [Fact]
        public void SeedAddRow_SingleKeyAdd_WritesOnlyThatKey()
        {
            // 单键添加（面板一次只加一行）不得顺带落别的键：summon + formation → 字典只有 formation
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_SEED_A2B" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon });
            string seed = SkillForgeEditing.SeedPayloadAddRowValue(SkillPayloadKind.Summon, SkillEntityParamKeys.Formation);
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.Added,
                SkillForgeEditing.TryAddPayloadParam(def, 0, SkillEntityParamKeys.Formation, seed));
            Assert.Equal("single", SkillForgeEditing.GetPayloadParam(def, 0, SkillEntityParamKeys.Formation));
            Assert.Equal(new[] { SkillEntityParamKeys.Formation }, SkillForgeEditing.GetPayloadParamKeys(def, 0));
            // 空值路径不落键（种子为 null 的键，面板保持空，提交被拒）
            Assert.Equal(SkillForgeEditing.ParamDictAddResult.EmptyValue,
                SkillForgeEditing.TryAddPayloadParam(def, 0, SkillEntityParamKeys.Unit, ""));
            // JSON 往返：种子值经序列化/反序列化不丢
            string json = SkillDefV3Json.Serialize(def);
            Assert.True(SkillDefV3Json.TryDeserialize(json, out SkillDefV3 back, out string error), error);
            Assert.Equal("single", SkillForgeEditing.GetPayloadParam(back, 0, SkillEntityParamKeys.Formation));
        }

        // ============================================================================================
        // G3 排布纯函数
        // ============================================================================================

        [Theory]
        [InlineData("single")]
        [InlineData("circle")]
        [InlineData("line")]
        [InlineData("random")]
        public void Layout_OffsetCountEqualsClampedCount(string formation)
        {
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(Map("count", "4", "formation", formation, "radius", "2"), out p, out error), error);
            var offsets = SkillEntityLayout.ComputeOffsets(p, 123, 456);
            Assert.Equal(4, offsets.Count);
            Assert.All(offsets, o => Assert.Equal(0f, o.Y));       // 排布只给水平偏移，宿主自行贴地
        }

        [Fact]
        public void Layout_CircleIsEvenlySpacedAtRadius()
        {
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(Map("count", "4", "formation", "circle", "radius", "3"), out p, out error), error);
            var offsets = SkillEntityLayout.ComputeOffsets(p, 0, 0);
            Assert.Equal(4, offsets.Count);
            foreach (var o in offsets)
            {
                Assert.Equal(3f, o.LengthHorizontal, 3);          // 每个都在半径 3 的圆上
            }
            // 首尾对称：第 0 个在 +X，第 2 个在 -X
            Assert.Equal(3f, offsets[0].X, 3);
            Assert.Equal(-3f, offsets[2].X, 3);
        }

        [Fact]
        public void Layout_LineIsEvenlySpacedAlongLateralAxis()
        {
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(Map("count", "3", "formation", "line", "radius", "3"), out p, out error), error);
            var offsets = SkillEntityLayout.ComputeOffsets(p, 0, 0);
            Assert.Equal(3, offsets.Count);
            Assert.All(offsets, o => Assert.Equal(0f, o.Z, 4));   // 横列只在侧向（X）分布
            Assert.True(offsets[0].X < offsets[1].X && offsets[1].X < offsets[2].X);
        }

        [Fact]
        public void Layout_RandomIsDeterministicPerSeed()
        {
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(Map("count", "4", "formation", "random", "radius", "2"), out p, out error), error);
            var a = SkillEntityLayout.ComputeOffsets(p, 11, 22);
            var b = SkillEntityLayout.ComputeOffsets(p, 11, 22);
            var c = SkillEntityLayout.ComputeOffsets(p, 99, 22);
            for (int i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].X, b[i].X);   // 同种子必同结果（xUnit 可断言，不看随机）
                Assert.Equal(a[i].Z, b[i].Z);
            }
            bool differs = false;
            for (int i = 0; i < a.Count; i++)
            {
                if (Math.Abs(a[i].X - c[i].X) > 0.0001f || Math.Abs(a[i].Z - c[i].Z) > 0.0001f) differs = true;
            }
            Assert.True(differs, "不同种子应给出不同散布");
        }

        [Fact]
        public void Layout_SingleReturnsOrigin()
        {
            var offsets = SkillEntityLayout.ComputeOffsets(SummonParams.Default, 1, 2);
            Assert.Single(offsets);
            Assert.True(offsets[0].IsZero);
        }

        // ============================================================================================
        // G4 领域判定 + 护盾生命周期纯规则
        // ============================================================================================

        [Fact]
        public void Shield_RefreshModeAddIsLegacyBehaviour()
        {
            // 缺省 add：同源再上盾 = 累加（旧行为）；refresh：取较大；overwrite：直接替换
            var ledger = new StatusLedger();
            var req = new StatusRequest { SourceKey = "skill:x:shield_hp", Stat = StatusStat.ShieldHP, Value = 10f, Duration = 10f };
            ledger.Apply(req, 0f);
            Assert.Equal(10f, ledger.GetStat(StatusStat.ShieldHP, 0f), 3);
            ledger.Apply(req, 0f);
            Assert.Equal(20f, ledger.GetStat(StatusStat.ShieldHP, 0f), 3);

            var refreshLedger = new StatusLedger();
            refreshLedger.Apply(new StatusRequest
            {
                SourceKey = "skill:y:shield_hp", Stat = StatusStat.ShieldHP, Value = 20f, Duration = 10f,
                ShieldRefresh = ShieldRefreshMode.Refresh
            }, 0f);
            refreshLedger.Apply(new StatusRequest
            {
                SourceKey = "skill:y:shield_hp", Stat = StatusStat.ShieldHP, Value = 8f, Duration = 10f,
                ShieldRefresh = ShieldRefreshMode.Refresh
            }, 0f);
            Assert.Equal(20f, refreshLedger.GetStat(StatusStat.ShieldHP, 0f), 3);

            var overwriteLedger = new StatusLedger();
            overwriteLedger.Apply(new StatusRequest
            {
                SourceKey = "skill:z:shield_hp", Stat = StatusStat.ShieldHP, Value = 20f, Duration = 10f,
                ShieldRefresh = ShieldRefreshMode.Overwrite
            }, 0f);
            overwriteLedger.Apply(new StatusRequest
            {
                SourceKey = "skill:z:shield_hp", Stat = StatusStat.ShieldHP, Value = 5f, Duration = 10f,
                ShieldRefresh = ShieldRefreshMode.Overwrite
            }, 0f);
            Assert.Equal(5f, overwriteLedger.GetStat(StatusStat.ShieldHP, 0f), 3);
        }

        // ============================================================================================
        // G5 值域校验（plan 编译期硬错）
        // ============================================================================================

        [Theory]
        [InlineData("summon:formation=spiral")]
        [InlineData("summon:count=0")]
        [InlineData("summon:count=-1")]
        // R3a2：shatter / shatter_radius / field_tag / field_finisher / overflow 已不在白名单 ⇒ 写了直接拒红
        [InlineData("apply_buff:stat=shield_hp,shatter=9")]
        [InlineData("apply_buff:stat=shield_hp,shatter_radius=2")]
        [InlineData("apply_buff:stat=damage_pct,value=10,shatter=1")]
        public void Compile_RejectsBadEntityParams(string payloads)
        {
            SkillPrimitivePlan plan;
            string error;
            bool ok = SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.Self, "", SkillDelivery.Instant, "", payloads), out plan, out error);
            Assert.False(ok, "应拒绝：" + payloads);
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Theory]
        [InlineData("summon:count=2,formation=circle,duration=6,scale=1.2,radius=2")]
        [InlineData("apply_buff:stat=shield_hp,value=30,duration=8,refresh=refresh")]
        [InlineData("heal_resource:resource=hp,amount=20")]
        [InlineData("damage:scale=1,type=fire,stagger=1.5,knockback=2")]
        public void Compile_AcceptsEntityParams(string payloads)
        {
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.Self, "", SkillDelivery.Instant, "", payloads), out plan, out error), error);
        }

        // ============================================================================================
        // G6 形态归属（field_tag/field_finisher 只属持续区域）+ 陷阱参数面回归锁
        // ============================================================================================

        private static SkillDefV3 DefWithDelivery(SkillDelivery delivery, params (string k, string v)[] payloadPairs)
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_09",
                WuhunId = "W01",
                School = "强攻",
                Name = "实体面",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = delivery
            };
            if (delivery == SkillDelivery.PersistentZone)
            {
                def.DeliveryParams["radius"] = "5";
                def.DeliveryParams["duration"] = "6";
                def.DeliveryParams["tick_interval"] = "1";
            }
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            for (int i = 0; i < payloadPairs.Length; i++) payload.Params[payloadPairs[i].k] = payloadPairs[i].v;
            def.Payloads.Add(payload);
            return def;
        }

        [Fact]
        public void Trap_PersistentZoneTriggerOnEnter_KeepsRearmAndLifetimeParams()
        {
            // 陷阱回归锁：伪陷阱 = persistent_zone + trigger_on_enter；重装次数 charges / 武装延迟 delay /
            // 重装间隔 tick_interval / 存续 duration 四个参数均已被 DeliveryPlan 承接（本单只核实不改）
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(
                Row(SkillTargeting.EnemyCircleSelf, "radius=4", SkillDelivery.PersistentZone,
                    "radius=4;duration=8;tick_interval=1.5;trigger_on_enter=1;charges=3;delay=0.5",
                    "damage:scale=1,type=fire"),
                out plan, out error), error);
            Assert.True(plan.Delivery.TriggerOnEnter);
            Assert.Equal(3, plan.Delivery.Charges);
            Assert.Equal(0.5f, plan.Delivery.Delay, 3);
            Assert.Equal(1.5f, plan.Delivery.TickInterval, 3);
            Assert.Equal(8f, plan.Delivery.Duration, 3);
        }

        // ============================================================================================
        // refine#2（闸门 24955）缺口回补断言
        // ============================================================================================

        // ---- ① 召唤 cap 语义：上限单源 3~5；淘汰只动同来源 ----

        [Fact]
        public void Summon_CapUsesSharedSingleSource_AndIsNotSpawnCount()
        {
            Assert.Equal(BossMechanicRules.MaxSummonCap, SkillSummonRoster.CapFor(9));
            Assert.Equal(BossMechanicRules.MinSummonCap, SkillSummonRoster.CapFor(1));
            Assert.Equal(BossMechanicRules.DefaultSummonCap, SkillSummonRoster.CapFor(0));

            // 「本次出几只」与「登记表上限」不得混用：count=1 就是一个，不是 3 个
            SummonParams p;
            string error;
            Assert.True(SummonParams.TryParse(Map("count", "1"), out p, out error), error);
            Assert.Equal(1, p.EffectiveCount);
            Assert.Equal(BossMechanicRules.MinSummonCap, SkillSummonRoster.CapFor(p.EffectiveCount));
        }

        [Fact]
        public void Summon_EvictionNeverTouchesOtherSources()
        {
            // 登记表里只有其它来源的幻影：本来源只召 1 只，一只也不许淘汰。
            var keys = new[] { "S02_summon", "S02_summon", "CUST_OTHER" };
            var evictions = SkillSummonRoster.SelectEvictions(keys, "CUST_MINE", BossMechanicRules.DefaultSummonCap, 1);
            Assert.Empty(evictions);
        }

        [Fact]
        public void Summon_EvictionRemovesOldestOfSameSourceOnly()
        {
            // 本来源 4 只 + 其它来源 1 只；cap=3、本次出 1 → 本来源只能留 2 → 淘汰本来源最老 2 只，其它来源不动
            var keys = new[] { "CUST_MINE", "CUST_MINE", "CUST_OTHER", "CUST_MINE", "CUST_MINE" };
            var evictions = SkillSummonRoster.SelectEvictions(keys, "CUST_MINE", 3, 1);
            Assert.Equal(new[] { 0, 1 }, evictions.ToArray());
        }

        [Fact]
        public void Summon_EvictionSourceLock()
        {
            string spawn = ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), "public static int SpawnSummons");
            Assert.Contains("SkillSummonRoster.CapFor", spawn);
            Assert.Contains("EvictSameSource", spawn);
            Assert.DoesNotContain("list[0]", spawn);   // 旧的无差别淘汰入口已删

            string evict = ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), "private static int EvictSameSource");
            Assert.Contains("SkillSummonRoster.SelectEvictions", evict);

            // 机制召唤也同口径（不残杀其它来源）
            string dispatch = ExtractMethodBody(ReadSource("src", "BossMechanicRuntime.cs"), "public static bool DispatchSummon");
            Assert.Contains("EvictSameSource", dispatch);
            Assert.DoesNotContain("list.RemoveAt(0)", dispatch);   // 旧的无差别「删最老」入口已删
        }

        // ---- ①b m14 端内回归 FAIL1：召根 effective cap（15）在腾位时不得被幻影闸重钳回 5 ----

        [Fact]
        public void Summon_ResolvedCapEntry_KeepsElderRootFifteen_WholeGroupLands()
        {
            // 端内现场：`[BossSummonUnit] spawned=15 cap=15` 但 `[SummonUnit] active` plateau=5、despawn 仅 5 条。
            // 机制：宿主循环每只调一次腾位，腾位内部又 CapFor(15)=5 ⇒ 第 6 只起每只静默消灭最老一只。
            int cap = BossMechanicRules.SummonUnitCapFor(BossMechanicRules.SummonMechanicKeyElderRoots,
                BossMechanicRules.ElderRootSpawnPerCastCount);
            Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount, cap);

            var keys = new List<string>();
            for (int i = 0; i < cap; i++)
            {
                var evictions = SkillSummonRoster.SelectEvictionsForCap(
                    keys, BossMechanicRules.SummonMechanicKeyElderRoots, cap, 1);
                Assert.Empty(evictions);
                keys.Add(BossMechanicRules.SummonMechanicKeyElderRoots);
            }
            Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount, keys.Count);   // 15 只全部落位

            // 反向自证：同一组 keys 走「默认入口（幻影口径）」就是 FAIL1 的 11 只被抢——证明上面走的确实是另一条路
            Assert.Equal(BossMechanicRules.MaxSummonCap, SkillSummonRoster.CapFor(cap));
            var phantomEvictions = SkillSummonRoster.SelectEvictions(
                keys, BossMechanicRules.SummonMechanicKeyElderRoots, cap, 1);
            Assert.Equal(keys.Count - BossMechanicRules.MaxSummonCap + 1, phantomEvictions.Count);
        }

        [Fact]
        public void Summon_ResolvedCapEntry_EvictsOnlyWhenOverCap_AndOnlySameSource()
        {
            var keys = new List<string>();
            for (int i = 0; i < BossMechanicRules.ElderRootSpawnPerCastCount; i++) keys.Add("S02_summon");

            // 已满员（15/15）再来一只 ⇒ 淘汰最老 1 只（腾位语义保留，不是「永不淘汰」）
            Assert.Equal(new[] { 0 }, SkillSummonRoster.SelectEvictionsForCap(keys, "S02_summon", 15, 1).ToArray());

            // 其它来源占位不参与本来源的腾位（只动同来源）
            keys.Add("S02_other");
            Assert.Empty(SkillSummonRoster.SelectEvictionsForCap(keys, "S02_summon", 16, 1));
            // cap 骤降时也只淘汰本来源（本来源 15 只全进候选，其它来源那 1 只永不出现）
            var squeezed = SkillSummonRoster.SelectEvictionsForCap(keys, "S02_summon", 1, 1);
            Assert.Equal(BossMechanicRules.ElderRootSpawnPerCastCount, squeezed.Count);
            Assert.DoesNotContain(15, squeezed);   // 下标 15 = S02_other，绝不进腾位名单
        }

        [Fact]
        public void SummonUnitRuntime_EvictionUsesResolvedCapEntry_NotPhantomClampEntry()
        {
            // 源码锁（先剔注释再匹配）：真单位宿主腾位必须走「已定档 cap 直用」入口，
            // 且方法体内零 CapFor / 零 ClampSummonCap —— 否则宿主又把上游裁决钳回去了。
            string evict = ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", "SummonUnitRuntime.cs")),
                "private static int EvictSameSource");
            Assert.Contains("SkillSummonRoster.SelectEvictionsForCap(", evict);
            Assert.DoesNotContain("SkillSummonRoster.SelectEvictions(", evict);
            Assert.DoesNotContain("SkillSummonRoster.CapFor", evict);
            Assert.DoesNotContain("ClampSummonCap", evict);

            // 宿主确实把**调用方给的 cap** 原样传进腾位（没有中途另算一份）
            string spawn = ExtractMethodBody(
                SourceLockKit.StripComments(ReadSource("src", "SummonUnitRuntime.cs")),
                "public static DdBossSummonUnit Spawn(");
            Assert.Contains("EvictSameSource(list, sourceKey, cap, 1);", spawn);
        }

        // ---- ② 领域句柄化注销 ----

        [Fact]
        public void FieldRegistry_UnregisterByHandleKeepsSiblings()
        {
            var reg = new FieldSlotRegistry<object>();
            var first = new object();
            var second = new object();
            int a = reg.Register(first, 100f);
            int b = reg.Register(second, 100f);
            Assert.True(a > 0 && b > 0 && a != b);
            Assert.Equal(2, reg.Count);

            Assert.True(reg.Unregister(a));
            Assert.Equal(1, reg.Count);
            Assert.Same(second, reg.Items[0]);     // 另一片仍在
            Assert.Null(reg.Get(a));

            Assert.False(reg.Unregister(a));       // 幂等
            Assert.False(reg.Unregister(0));
            Assert.True(reg.Unregister(b));
            Assert.Equal(0, reg.Count);
        }

        [Fact]
        public void FieldRegistry_PruneDropsExpiredOrDeadOnly()
        {
            var reg = new FieldSlotRegistry<object>();
            var live = new object();
            var dead = new object();
            reg.Register(live, 100f);
            reg.Register(dead, 100f);
            reg.Register(new object(), 5f);        // 过期

            reg.Prune(50f, v => !ReferenceEquals(v, dead));
            Assert.Equal(1, reg.Count);
            Assert.Same(live, reg.Items[0]);
        }

        [Fact]
        public void FieldRuntime_RegistryRemoved_WithRetiredKeys()
        {
            // R3a2：field_tag / field_finisher 两键机制整删 ⇒ 领域登记中心（DdFieldRuntime）
            // 与域组件的登记/注销 wiring 一并消失；实体账本的句柄路径保留（另一套子系统）。
            string zone = ReadSource("src", "SkillPrimitiveComponents.cs");
            Assert.DoesNotContain("DdFieldRuntime.", zone);
            Assert.Contains("DdEntityHandleRuntime.Register", zone);
            // 台账容器 FieldSlotRegistry 保留（实体账本仍在复用，禁随领域登记一起删）
            string core = ReadSource("src", "Core", "SkillEntityParams.cs");
            Assert.Contains("class FieldSlotRegistry<", core);
        }

        // ---- ③ 破盾表现（G6）：先规格、后表现，表现过门、伤害门外 ----

        // ---- ④ overflow 转盾单源 ----

        // ---- ⑤ 护盾 Add 模式只钳新增、不下调既有 ----

        [Fact]
        public void Shield_AddModeNeverLowersExistingValue()
        {
            var ledger = new StatusLedger();
            ledger.Apply(new StatusRequest
            {
                SourceKey = "A", Stat = StatusStat.ShieldHP, Value = 30f, Duration = 10f, ShieldMaxCap = 50f
            }, 0f);
            ledger.Apply(new StatusRequest
            {
                SourceKey = "B", Stat = StatusStat.ShieldHP, Value = 40f, Duration = 10f
            }, 0f);

            var caps = new StatusCaps { ShieldMaxCap = float.PositiveInfinity };
            Assert.Equal(70f, ledger.GetStat(StatusStat.ShieldHP, 0f, caps), 3);

            // A 再上一次：headroom=0 → 新增为 0；旧实现会把 A 从 30 下调到 10（总 50）
            ledger.Apply(new StatusRequest
            {
                SourceKey = "A", Stat = StatusStat.ShieldHP, Value = 5f, Duration = 10f, ShieldMaxCap = 50f
            }, 0f);
            Assert.Equal(70f, ledger.GetStat(StatusStat.ShieldHP, 0f, caps), 3);
        }

        // ---- ⑥ 自动描述（G1）+ 领域终结 lint 黄（G5）----
        [Fact]
        public void Describe_SummonSpeaksResult()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_09_DESC",
                WuhunId = "W01",
                School = "强攻",
                Name = "召唤",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon };
            payload.Params["count"] = "2";
            payload.Params[SkillEntityParamKeys.Formation] = "circle";
            payload.Params["duration"] = "8";
            payload.Params["scale"] = "1.5";
            def.Payloads.Add(payload);

            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("召唤 2 只", desc);
            Assert.Contains("环绕", desc);
            Assert.Contains("存续 8 秒", desc);
            Assert.Contains("1.5 倍", desc);
            Assert.DoesNotContain("formation=", desc);   // 讲结果不讲实现
        }

        [Fact]
        public void Describe_SummonDefaultsToOneAndSeven()
        {
            var def = new SkillDefV3
            {
                Kind = SkillDefKind.Active,
                SkillId = "CUST_09_DESC2",
                WuhunId = "W01",
                School = "强攻",
                Name = "召唤",
                Targeting = SkillTargeting.Self,
                Delivery = SkillDelivery.Instant
            };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Summon });
            string desc = SkillForgeDescription.Generate(def);
            Assert.Contains("召唤 1 只", desc);
            Assert.Contains("存续 7 秒", desc);
            Assert.DoesNotContain("体型", desc);   // 1.0 倍不写
        }

        // ---- ⑦ refine#3 → R3a2：heal_resource 的 refresh 放行；shatter/overflow 已随键删 ----

        [Fact]
        public void HealKind_KeepsOnlyZoneAndCoreKeys()
        {
            // 正：zone_duration 放行（治疗箭持续领域片）
            Assert.True(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.HealResource, SkillEntityParamKeys.ZoneDuration));
            // R3a2：refresh 在 heal 上已零消费（overflow 转盾删）⇒ 一并摘出白名单
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.HealResource, SkillEntityParamKeys.Refresh));
            // 反：R3a2 已删的 shatter / shatter_radius / overflow 三键在 heal_resource 上也不可写
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.HealResource, "shatter"));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.HealResource, "shatter_radius"));
            Assert.False(SkillParamRules.IsPayloadKeyConsumedByKind(SkillPayloadKind.HealResource, "overflow"));
        }

        // ---------------- 源码锁辅助（照 SkillDisplacementFamilyTests 范式） ----------------

        private static string ReadSource(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), Path.Combine(parts));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ExtractMethodBody(string source, string signature)
        {
            // 单源实现见 tests/SourceLockKit.cs（花括号配对跳过字符串/注释/char 字面量）
            return SourceLockKit.ExtractMethodBody(source, signature);
        }

        /// <summary>门控归属判定委托 tests/SourceLockKit.cs 单源（配平阶段跳过字面量/注释花括号）。前提：锚点行内不得出现字面量花括号——字符串 "{" 会让起点提前、块找不到（false），char '{' 会被当真实开块、块判得更大，两者都与本意不符；当前调用均满足该前提。</summary>
        private static bool IsInsideGateBlock(string body, int gateIndex, int needleIndex)
        {
            return SourceLockKit.IsInsideBracedBlock(body, gateIndex, needleIndex);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        // ---------------- ActiveSkillRowV2 构造（照 BuffSemanticsChainTests 范式） ----------------

        private static ActiveSkillRowV2 Row(
            SkillTargeting targeting,
            string targetParams,
            SkillDelivery delivery,
            string deliveryParams,
            string payloads)
        {
            SkillParamMap tp;
            SkillParamMap dp;
            string error;
            Assert.True(SkillParamSyntax.TryParseParamMap(targetParams, out tp, out error), error);
            Assert.True(SkillParamSyntax.TryParseParamMap(deliveryParams, out dp, out error), error);
            List<SkillPayloadSpec> parsedPayloads;
            Assert.True(SkillParamSyntax.TryParsePayloadList(payloads, out parsedPayloads, out error), error);

            return new ActiveSkillRowV2
            {
                SkillId = "TEST_09",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "测试技能",
                School = "强攻",
                Targeting = targeting,
                TargetParams = tp,
                Delivery = delivery,
                DeliveryParams = dp,
                Payloads = parsedPayloads
            };
        }
    }
}
