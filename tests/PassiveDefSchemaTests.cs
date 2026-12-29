using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 被动入池波 · S1：V3 被动效果容器三键（passive_effects / passive_condition / scope_tag）
    // 规格：`E:/tools/dd-backlog/skill-rewrite/passive-pool-spec.md` §1.3 / §8 决策①②③⑦ / 附录 B（选 A 案）。
    //
    // 锁面（每面都有独立断言，禁「一条大测试糊全部」）：
    //   1) 三键 JSON 读写：空/非空往返幂等、键序归一、写入位置（无条件写键）、值字节保真；
    //   2) 折叠语义：Fold = `k=v;k=v`（键 Ordinal 升序、值逐字节），折叠结果直接喂既有
    //      SkillParamRules.TryParseEffects / TryParseCondition（白名单/非数字/写 0 不写第二份）；
    //   3) 值域：35 效果键 / 7 条件键（不含 chance/icd）/ 18 流派标签 + def_version 容器下界 2；
    //   4) CSV 口径同源：四表校验器用同一个 PassiveScopeTags 谓词（死标签 `strike`/`sword` 一律红）；
    //   5) 元数据/标签/编辑器往返（参数字典编辑器文本形态）+ link-only 壳开关（漏加必爆风险）；
    //   6) 既有库零影响：506 条内置定义（容器全空、def_version=1）在新校验下全过。
    // ============================================================================================
    public class PassiveDefSchemaTests
    {
        private const string EffectsKey = "passive_effects";
        private const string ConditionKey = "passive_condition";
        private const string ScopeTagKey = "scope_tag";

        // ============================================================================================
        // 1. 三键 JSON 读写
        // ============================================================================================

        [Fact]
        public void Serialize_WritesThreeKeysUnconditionally_EvenWhenEmpty()
        {
            var def = new SkillDefV3 { SkillId = "CUST_PASS_EMPTY" };
            string json = SkillDefV3Json.Serialize(def);

            // 无条件写键（与 target_params/shared_for 同口径）：空容器也写 `{}` / `""`，键存在性进哈希口径
            Assert.Contains("\"passive_effects\":{}", json, StringComparison.Ordinal);
            Assert.Contains("\"passive_condition\":{}", json, StringComparison.Ordinal);
            Assert.Contains("\"scope_tag\":\"\"", json, StringComparison.Ordinal);
        }

        [Fact]
        public void RoundTrip_EmptyContainer_IsByteIdempotent()
        {
            var def = new SkillDefV3 { SkillId = "CUST_PASS_EMPTY", Kind = SkillDefKind.Passive };
            string first = SkillDefV3Json.Serialize(def);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(first, out back, out error), error);
            Assert.NotNull(back.PassiveEffects);
            Assert.NotNull(back.PassiveCondition);
            Assert.Empty(back.PassiveEffects);
            Assert.Empty(back.PassiveCondition);
            Assert.Equal("", back.ScopeTag);

            string second = SkillDefV3Json.Serialize(back);
            Assert.Equal(first, second);
        }

        [Fact]
        public void RoundTrip_NonEmptyContainer_PreservesValueBytes()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_PASS_FULL",
                Kind = SkillDefKind.Passive,
                PassiveMode = PassiveMode.Aura,
                PassiveTrigger = PassiveTrigger.AllyAura,
                DefVersion = PassiveDefParamRules.ContainerDefVersion
            };
            def.PassiveEffects["hp_regen"] = "2";
            def.PassiveEffects["stamina_cost_pct"] = "-4";
            def.PassiveEffects["res_all_pct"] = "0.8";
            def.PassiveCondition["radius"] = "10";
            def.PassiveCondition["duration"] = "7";
            def.ScopeTag = PassiveScopeTags.Slash;

            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);

            Assert.Equal(3, back.PassiveEffects.Count);
            Assert.Equal("2", back.PassiveEffects["hp_regen"]);
            Assert.Equal("-4", back.PassiveEffects["stamina_cost_pct"]);   // 负值合法且逐字节保真
            Assert.Equal("0.8", back.PassiveEffects["res_all_pct"]);       // 不经浮点格式化
            Assert.Equal("10", back.PassiveCondition["radius"]);
            Assert.Equal("7", back.PassiveCondition["duration"]);
            Assert.Equal(PassiveScopeTags.Slash, back.ScopeTag);

            // 反序列化 → 再序列化逐字节相等（键序由 Dict() 内部 Ordinal 排序归一）
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void RoundTrip_InputKeyOrderIrrelevant_SameCanonicalJson()
        {
            // 同一份内容，容器键书写顺序相反 ⇒ 规范化 JSON 必须逐字节相等（哈希口径与书写顺序无关）
            string a = "{\"skill_id\":\"CUST_PASS_ORDER\",\"type\":\"passive\",\"passive_effects\":{\"hp_regen\":\"2\",\"carry_weight\":\"30\"}}";
            string b = "{\"skill_id\":\"CUST_PASS_ORDER\",\"type\":\"passive\",\"passive_effects\":{\"carry_weight\":\"30\",\"hp_regen\":\"2\"}}";

            SkillDefV3 da, db;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(a, out da, out error), error);
            Assert.True(SkillDefV3Json.TryDeserialize(b, out db, out error), error);

            string ja = SkillDefV3Json.Serialize(da);
            Assert.Equal(ja, SkillDefV3Json.Serialize(db));
            Assert.Equal(SkillDefV3Hash.ComputeSha256(da), SkillDefV3Hash.ComputeSha256(db));
            // 折叠串同样归一（下游 lint / 迁移看到的是同一串）
            Assert.Equal("carry_weight=30;hp_regen=2", PassiveDefParamRules.Fold(da.PassiveEffects));
        }

        [Fact]
        public void Deserialize_MissingKeysOnLegacyDefinition_StayAtDefaults()
        {
            // 前向兼容的镜像面：老定义（无三键）读进来必须是空容器 + 空标签，且回写即补键（换包边界已知）
            string legacy = "{\"skill_id\":\"CUST_LEGACY\",\"type\":\"passive\",\"def_version\":1}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(legacy, out def, out error), error);
            Assert.Empty(def.PassiveEffects);
            Assert.Empty(def.PassiveCondition);
            Assert.Equal("", def.ScopeTag);
            Assert.Contains("\"passive_effects\":{}", SkillDefV3Json.Serialize(def), StringComparison.Ordinal);
        }

        // ============================================================================================
        // 2. 折叠语义（k=v;k=v，键 Ordinal 升序，值逐字节）
        // ============================================================================================

        [Fact]
        public void Fold_SortsKeysOrdinal_AndUsesCsvSeparators()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "hp_regen", "2" },
                { "carry_weight", "30" },
                { "affinity", "-4" },
            };
            Assert.Equal("affinity=-4;carry_weight=30;hp_regen=2", PassiveDefParamRules.Fold(d));
            Assert.Equal("", PassiveDefParamRules.Fold(null));
            Assert.Equal("", PassiveDefParamRules.Fold(new Dictionary<string, string>()));
        }

        [Fact]
        public void Fold_ResultIsAcceptedByExistingParsers_SingleSourceOfJudgements()
        {
            // 折叠串 = CSV 列原样语法 ⇒ 既有解析器直接吃（不再写第二套白名单/数值判据）
            var effects = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "hp_regen", "2" }, { "stamina_cost_pct", "-4" },
            };
            SkillParamMap map;
            string error;
            Assert.True(SkillParamRules.TryParseEffects(PassiveDefParamRules.Fold(effects), out map, out error), error);
            Assert.Equal("-4", map.GetRaw("stamina_cost_pct"));

            var condition = new Dictionary<string, string>(StringComparer.Ordinal) { { "radius", "10" }, { "duration", "7" } };
            Assert.True(SkillParamRules.TryParseCondition(PassiveTrigger.AllyAura, PassiveDefParamRules.Fold(condition), out map, out error), error);
            Assert.Equal("10", map.GetRaw("radius"));
        }

        // ============================================================================================
        // 3. 值域
        // ============================================================================================

        [Fact]
        public void Effects_AcceptsWhitelistedKeys_IncludingAllThirtySixAndNegativeValues()
        {
            string error;
            for (int i = 0; i < SkillParamRules.EffectKeys.Count; i++)
            {
                string key = SkillParamRules.EffectKeys[i];
                // 取 -1：36 键里最小的写侧帽是 spirit_regen ±20（内置 max 2 × 10），故 -1 全键合法且仍是负值
                var single = new Dictionary<string, string>(StringComparer.Ordinal) { { key, "-1" } };
                Assert.True(PassiveDefParamRules.TryValidateEffects(single, out error), key + " 应被接受：" + error);
            }
            // 35 → 36：+1 = 对敌槽 hit_slow_pct（命中减速，作用于目标）
            Assert.Equal(36, SkillParamRules.EffectKeys.Count);
        }

        [Fact]
        public void Effects_RejectsUnknownKey_NonNumeric_AndZero()
        {
            string error;
            Assert.False(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "dmg_pct", "5" } }, out error));
            Assert.Contains("dmg_pct", error, StringComparison.Ordinal);

            Assert.False(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "hp_regen", "abc" } }, out error));
            Assert.Contains("不是数字", error, StringComparison.Ordinal);

            Assert.False(PassiveDefParamRules.TryValidateEffects(
                new Dictionary<string, string> { { "hp_regen", "0" } }, out error));
            Assert.Contains("0", error, StringComparison.Ordinal);
        }

        [Fact]
        public void Effects_EmptyIsSchemaLegal_LintDecidesRequirement()
        {
            // 空容器在本层合法（506 条既有定义全空）；「必然无感」的红码 passive_effects_required 归 04 lint（S3）
            string error;
            Assert.True(PassiveDefParamRules.TryValidateEffects(new Dictionary<string, string>(), out error));
            Assert.True(PassiveDefParamRules.TryValidateEffects(null, out error));
        }

        [Fact]
        public void Condition_RejectsTopLevelizedChanceAndIcd()
        {
            string error;
            Assert.False(PassiveDefParamRules.TryValidateCondition(PassiveTrigger.OnHit,
                new Dictionary<string, string> { { SkillParamRules.ChanceKey, "50" } }, out error));
            Assert.Contains("chance", error, StringComparison.Ordinal);
            Assert.Contains("顶层", error, StringComparison.Ordinal);

            Assert.False(PassiveDefParamRules.TryValidateCondition(PassiveTrigger.OnHit,
                new Dictionary<string, string> { { SkillParamRules.IcdKey, "3" } }, out error));
            Assert.Contains("icd", error, StringComparison.Ordinal);
        }

        [Fact]
        public void Condition_AcceptsTheSevenRemainingKeys_AndRejectsUnknown()
        {
            // 键域 = ConditionKeys 去掉 chance/icd（余 7），派生自词表而非手写
            Assert.Equal(7, PassiveDefParamRules.ConditionKeyList.Count);
            Assert.DoesNotContain(SkillParamRules.ChanceKey, PassiveDefParamRules.ConditionKeyList);
            Assert.DoesNotContain(SkillParamRules.IcdKey, PassiveDefParamRules.ConditionKeyList);

            string error;
            Assert.True(PassiveDefParamRules.TryValidateCondition(PassiveTrigger.AllyAura,
                new Dictionary<string, string> { { "radius", "10" }, { "include_self", "0" } }, out error), error);

            Assert.False(PassiveDefParamRules.TryValidateCondition(PassiveTrigger.AllyAura,
                new Dictionary<string, string> { { "bogus", "1" } }, out error));
            Assert.Contains("bogus", error, StringComparison.Ordinal);
        }

        [Fact]
        public void Condition_KeepsExistingTriggerJudgements()
        {
            string error;
            // trigger=none 不收 condition（既有判据，不重写）
            Assert.False(PassiveDefParamRules.TryValidateCondition(PassiveTrigger.None,
                new Dictionary<string, string> { { "radius", "10" } }, out error));
            Assert.Contains("trigger=none", error, StringComparison.Ordinal);

            // hp_below 必须给 hp_pct
            Assert.False(PassiveDefParamRules.TryValidateCondition(PassiveTrigger.HpBelow,
                new Dictionary<string, string> { { "duration", "4" } }, out error));
            Assert.Contains("hp_pct", error, StringComparison.Ordinal);

            // include_self 只认 0/1
            Assert.False(PassiveDefParamRules.TryValidateCondition(PassiveTrigger.AllyAura,
                new Dictionary<string, string> { { "include_self", "2" } }, out error));
        }

        [Fact]
        public void ScopeTag_AllEighteenRuntimeTagsAccepted_DeadTagsRejected()
        {
            Assert.Equal(18, PassiveScopeTags.AllTags.Count);
            string error;
            for (int i = 0; i < PassiveScopeTags.AllTags.Count; i++)
            {
                string tag = PassiveScopeTags.AllTags[i];
                Assert.True(PassiveDefParamRules.TryValidateScopeTag(tag, out error), tag + " 应被接受：" + error);
            }

            Assert.True(PassiveDefParamRules.TryValidateScopeTag("", out error));
            Assert.True(PassiveDefParamRules.TryValidateScopeTag(null, out error));
            // 归一：大小写/空白与运行时 EvaluateScopeModifier 同一谓词
            Assert.True(PassiveDefParamRules.TryValidateScopeTag(" Slash ", out error));
            Assert.True(PassiveDefParamRules.TryValidateScopeTag("TWO_HANDED", out error));

            // 死标签：引擎永不匹配，且 CSV 侧曾被当合法标识符放行（本波收紧的唯一实质变更）
            Assert.False(PassiveDefParamRules.TryValidateScopeTag("sword", out error));
            Assert.Contains("sword", error, StringComparison.Ordinal);
            Assert.False(PassiveDefParamRules.TryValidateScopeTag("strike", out error));
        }

        [Fact]
        public void DefVersion_ContainerRequiresAtLeastTwo_EmptyContainerUnconstrained()
        {
            string error;
            var withContainer = new SkillDefV3 { SkillId = "CUST_PASS_V", DefVersion = 1 };
            withContainer.PassiveEffects["hp_regen"] = "2";
            Assert.True(PassiveDefParamRules.HasContainer(withContainer));
            Assert.False(PassiveDefParamRules.TryValidateDefVersion(withContainer, out error));
            Assert.Equal(2, PassiveDefParamRules.ContainerDefVersion);
            Assert.Contains("def_version", error, StringComparison.Ordinal);

            withContainer.DefVersion = PassiveDefParamRules.ContainerDefVersion;
            Assert.True(PassiveDefParamRules.TryValidateDefVersion(withContainer, out error), error);

            // 条件 / 标签任一非空都算容器
            var conditionOnly = new SkillDefV3 { SkillId = "CUST_PASS_V2", DefVersion = 1 };
            conditionOnly.PassiveCondition["radius"] = "10";
            Assert.False(PassiveDefParamRules.TryValidateDefVersion(conditionOnly, out error));
            var tagOnly = new SkillDefV3 { SkillId = "CUST_PASS_V3", DefVersion = 1, ScopeTag = "slash" };
            Assert.False(PassiveDefParamRules.TryValidateDefVersion(tagOnly, out error));

            // 空容器 + def_version=1（既有 506 条形态）零影响
            var emptyContainer = new SkillDefV3 { SkillId = "CUST_PASS_V4", DefVersion = 1 };
            Assert.False(PassiveDefParamRules.HasContainer(emptyContainer));
            Assert.True(PassiveDefParamRules.TryValidateDefVersion(emptyContainer, out error));
        }

        // ============================================================================================
        // 4. CSV 口径同源（四表校验器吃同一个 PassiveScopeTags 谓词）
        // ============================================================================================

        [Fact]
        public void CsvValidator_RejectsDeadScopeTag_AndNamesTheLegalSet()
        {
            FourCsvValidationReport report = RunPassiveCsvWithScopeTag("W01_P05", "sword");
            Assert.False(report.IsValid, "死标签 sword 应被拒绝：" + report.ToReport());
            bool sawMessage = false;
            foreach (string error in report.Errors)
            {
                if (error.IndexOf("scope_tag", StringComparison.Ordinal) >= 0
                    && error.IndexOf("sword", StringComparison.Ordinal) >= 0
                    && error.IndexOf("slash", StringComparison.Ordinal) >= 0)
                {
                    sawMessage = true;
                    break;
                }
            }
            Assert.True(sawMessage, "错误文案未指向 18 词表：" + report.ToReport());
        }

        [Fact]
        public void CsvValidator_AcceptsRuntimeTag_OnSameRow()
        {
            // 同一行换成 18 词内的标签即通过（说明红的是**取值**，不是「带 scope_tag」本身）
            FourCsvValidationReport report = RunPassiveCsvWithScopeTag("W01_P05", PassiveScopeTags.Blunt);
            Assert.True(report.IsValid, report.ToReport());
        }

        [Fact]
        public void RealPassiveCsv_AllScopeTagsAreRuntimeTags()
        {
            // 真实四表口径自检（规格 §1.3③「504 行实测 16 个取值全在 18 词内」）：读真 CSV 逐行核
            string path = Path.Combine(RepoRoot(), "data", "passive_skill_defs.csv");
            Assert.True(File.Exists(path), "找不到被动表：" + path);
            string[] lines = File.ReadAllText(path, Encoding.UTF8).Split('\n');
            int checkedRows = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Length == 0) continue;
                string[] cols = line.Split('|');
                Assert.True(cols.Length >= 9, "第 " + (i + 1) + " 行列数不足：" + line);
                string tag = cols[8].Trim();
                if (tag.Length == 0) continue;
                Assert.True(PassiveScopeTags.IsKnown(tag), "第 " + (i + 1) + " 行 scope_tag '" + tag + "' 不在 18 词表内");
                checkedRows++;
            }
            Assert.Equal(131, checkedRows); // 规格 §附录A：131 行带 scope_tag（16 个取值）
        }

        // ============================================================================================
        // 5. 元数据 / 标签 / 编辑器往返 / 壳开关
        // ============================================================================================

        [Fact]
        public void Meta_ThreeKeys_HaveExpectedShape()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet(EffectsKey, out meta));
            Assert.Equal(SkillDefValueType.Object, meta.ValueType);
            Assert.Equal(SkillDefControlKind.Group, meta.ControlKind);
            Assert.Equal("{}", meta.Default);

            Assert.True(SkillDefFieldMetaTable.TryGet(ConditionKey, out meta));
            Assert.Equal(SkillDefValueType.Object, meta.ValueType);
            Assert.Equal(SkillDefControlKind.Group, meta.ControlKind);

            Assert.True(SkillDefFieldMetaTable.TryGet(ScopeTagKey, out meta));
            Assert.Equal(SkillDefValueType.String, meta.ValueType);
            Assert.Equal(SkillDefControlKind.Select, meta.ControlKind);
            Assert.Equal("", meta.Default);
            // 下拉选项 = 18 词单源（禁另写数组），且与运行时表逐项同序
            Assert.Equal(PassiveScopeTags.WireList, meta.RangeSpec.Allowed);
        }

        [Fact]
        public void Meta_TopLevelOrderKeepsOrdinalSort()
        {
            // TopLevelFieldNames 与序列化键序同源（Ordinal 升序）⇒ 三键必须落在各自 Ordinal 位置
            IReadOnlyList<string> names = SkillDefFieldMetaTable.TopLevelFieldNames;
            int condition = IndexOf(names, ConditionKey);
            int effects = IndexOf(names, EffectsKey);
            int payloads = IndexOf(names, "payloads");
            Assert.True(condition >= 0 && effects >= 0, "两键缺顶层元数据");
            // legacy 退役批·R2：passive_link / segments 顶层键已随机制删除 ⇒ 相邻关系退化为 condition < effects < payloads。
            Assert.True(condition < effects && effects < payloads, "被动两键排序错位");

            int school = IndexOf(names, "school");
            int scopeTag = IndexOf(names, ScopeTagKey);
            Assert.True(scopeTag >= 0, "scope_tag 缺顶层元数据");
            Assert.True(school < scopeTag, "scope_tag 应落在 school 之后");

            // 权威序 = 严格 Ordinal 升序（整体单调，任何插入错位都会红）
            for (int i = 1; i < names.Count; i++)
            {
                Assert.True(StringComparer.Ordinal.Compare(names[i - 1], names[i]) < 0,
                    "顶层键序非 Ordinal 升序：" + names[i - 1] + " > " + names[i]);
            }
        }

        [Fact]
        public void Labels_AndEnumValues_AreChinese()
        {
            Assert.Equal("被动效果", SkillForgeFieldLabels.Field(EffectsKey));
            Assert.Equal("被动条件", SkillForgeFieldLabels.Field(ConditionKey));
            // 基础卡文案批（FINAL-copy-spec §1）：改名「用途分类」→ 按新口径同步，不是放宽
            Assert.Equal("用途分类", SkillForgeFieldLabels.Field(ScopeTagKey));

            for (int i = 0; i < PassiveScopeTags.AllTags.Count; i++)
            {
                string tag = PassiveScopeTags.AllTags[i];
                string label = SkillForgeFieldLabels.EnumValue(ScopeTagKey, tag);
                Assert.False(string.IsNullOrEmpty(label), "流派标签「" + tag + "」中文为空");
                Assert.NotEqual(tag, label);
            }
        }

        [Fact]
        public void Editor_WholeDictTextRoundTrip_AndClearing()
        {
            var def = new SkillDefV3 { SkillId = "CUST_PASS_EDIT", Kind = SkillDefKind.Passive };
            def.PassiveEffects["hp_regen"] = "2";
            def.PassiveEffects["stamina_cost_pct"] = "-4";

            // 读：整字典 → `k=v;k=v`（Ordinal 升序）
            Assert.Equal("hp_regen=2;stamina_cost_pct=-4", SkillForgeFieldAccess.GetValue(def, EffectsKey));

            // 写：任意顺序文本 → 字典（值逐字节保真）
            Assert.True(SkillForgeFieldAccess.SetValue(def, EffectsKey, " carry_weight=30 ; hp_regen=3 "));
            Assert.Equal(2, def.PassiveEffects.Count);
            Assert.Equal("3", def.PassiveEffects["hp_regen"]);
            Assert.Equal("30", def.PassiveEffects["carry_weight"]);

            // 空文本 = 清空（合法缺省）
            Assert.True(SkillForgeFieldAccess.SetValue(def, EffectsKey, ""));
            Assert.Empty(def.PassiveEffects);

            // 语法切不开 ⇒ false 且不落脏值
            def.PassiveCondition["radius"] = "10";
            Assert.False(SkillForgeFieldAccess.SetValue(def, ConditionKey, "radius10;;"));
            Assert.Equal("10", def.PassiveCondition["radius"]);
        }

        [Fact]
        public void Editor_ParamSubKeyPaths_MatchTargetParamsPattern()
        {
            var def = new SkillDefV3 { SkillId = "CUST_PASS_EDIT2", Kind = SkillDefKind.Passive };
            // 子键形态（paramKey 通道）
            Assert.True(SkillForgeFieldAccess.SetValue(def, EffectsKey, "2", "hp_regen"));
            Assert.Equal("2", SkillForgeFieldAccess.GetValue(def, EffectsKey, "hp_regen"));
            Assert.True(SkillForgeFieldAccess.SetValue(def, EffectsKey, null, "hp_regen"));
            Assert.Equal("", SkillForgeFieldAccess.GetValue(def, EffectsKey, "hp_regen"));

            // 前缀形态（`passive_effects.<key>`，与 target_params.<key> 同款）
            Assert.True(SkillForgeFieldAccess.SetValue(def, SkillForgeFieldAccess.PassiveConditionPrefix + "radius", "12"));
            Assert.Equal("12", SkillForgeFieldAccess.GetValue(def, SkillForgeFieldAccess.PassiveConditionPrefix + "radius"));
            Assert.Equal("12", def.PassiveCondition["radius"]);
        }

        [Fact]
        public void Editor_ScopeTagIsNormalizedOnWrite()
        {
            var def = new SkillDefV3 { SkillId = "CUST_PASS_TAG", Kind = SkillDefKind.Passive };
            Assert.True(SkillForgeFieldAccess.SetValue(def, ScopeTagKey, " SLASH "));
            Assert.Equal(PassiveScopeTags.Slash, def.ScopeTag);
            Assert.Equal(PassiveScopeTags.Slash, SkillForgeFieldAccess.GetValue(def, ScopeTagKey));
            Assert.True(SkillForgeFieldAccess.SetValue(def, ScopeTagKey, ""));
            Assert.Equal("", def.ScopeTag);
        }

        [Fact]
        public void PassiveEngine_StaysFreeOfSkillDefV3()
        {
            // 规格 §1.6 源码锁：引擎只吃合成行（34 槽），禁把 V3 定义读进引擎造第二套公式
            string engine = ReadSource("src", "Core", "PassiveEngine.cs");
            Assert.DoesNotContain("SkillDefV3", engine, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 6. 既有库零影响（S1 是加法：既有 506 条在新校验下全过；S4 后 = 515 条，其中 9 条带容器）
        // ============================================================================================

        [Fact]
        public void BuiltinLibrary_PassesNewValidation_ZeroImpact()
        {
            string path = Path.Combine(RepoRoot(), "data", CoreTableCatalog.BuiltinLibraryFiles[0]);
            Assert.True(File.Exists(path), "找不到随包内置技能库：" + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "内置库载入失败：status=" + result.Status + " error=" + result.Error);
            Assert.NotNull(result.Defs);
            // 【被动入池波 S4 翻牌 2026-12-07】506 → 515（+9 条 W22 被动，均写 passive_effects）。
            // 【S 系落库波 2026-12-07】1010 → 1082（+72 条 S 系 Boss 主动技）（+495 条 CSV 被动）→ 1082（+72 条 S 系 Boss 主动）
            Assert.Equal(1562, result.Defs.Count);

            string error;
            int withContainer = 0;
            var containerIds = new List<string>();
            for (int i = 0; i < result.Defs.Count; i++)
            {
                SkillDefV3 def = result.Defs[i];
                if (PassiveDefParamRules.HasContainer(def)) { withContainer++; containerIds.Add(def.SkillId); }
                Assert.True(PassiveDefParamRules.TryValidateDefVersion(def, out error), def.SkillId + "：" + error);
                Assert.True(PassiveDefParamRules.TryValidateEffects(def.PassiveEffects, out error), def.SkillId + "：" + error);
                Assert.True(PassiveDefParamRules.TryValidateCondition(def.PassiveTrigger, def.PassiveCondition, out error), def.SkillId + "：" + error);
                Assert.True(PassiveDefParamRules.TryValidateScopeTag(def.ScopeTag, out error), def.SkillId + "：" + error);
            }
            // S1 只加 schema 时库里零条写容器；S4 落了 W22 9 条被动 ⇒ 恰 9 条；
            // 【被动 504 批 B 片翻牌 2026-12-07】9 → **504** = 全库被动子集（9 + 495 条），逐条都写了容器
            // （`HasContainer` = 效果/条件/标签三者之一非空）。锁两份：份数 + 「容器持有者恰是 `Kind==Passive` 集合」
            // （结构性口径，顺带坐实主动 506 条一条也没被写入容器）。
            Assert.Equal(984, withContainer);
            Assert.Equal(result.Defs.Where(d => d.Kind == SkillDefKind.Passive).Select(d => d.SkillId).OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                containerIds.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            // S4 那 9 条仍在其中（防误落：本片没有动过 W22）。
            Assert.Contains("W22_P01a", containerIds);
            Assert.Contains("W22_P09a", containerIds);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static int IndexOf(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        /// <summary>把夹具被动表某行的 scope_tag（第 9 列）改成指定值，再跑四表校验（全量模式）。</summary>
        private static FourCsvValidationReport RunPassiveCsvWithScopeTag(string skillId, string tag)
        {
            var sb = new StringBuilder();
            sb.Append(SkillV2Fixture.PassiveHeader).Append('\n');
            string[] rows = SkillV2Fixture.PassiveRows();
            bool replaced = false;
            for (int i = 0; i < rows.Length; i++)
            {
                string row = rows[i];
                if (row.StartsWith(skillId + "|", StringComparison.Ordinal))
                {
                    string[] cols = row.Split('|');
                    cols[8] = tag;
                    row = string.Join("|", cols);
                    replaced = true;
                }
                sb.Append(row).Append('\n');
            }
            Assert.True(replaced, "夹具里找不到被动行：" + skillId);

            FourCsvSourceData data = FourCsvSourceData.FromTexts(
                SkillV2Fixture.WuhunCsv(),
                SkillV2Fixture.ActiveCsv(),
                sb.ToString(),
                SkillV2Fixture.PresentationCsv());
            return FourCsvValidator.Validate(data, FourCsvValidatorOptions.Partial(SkillV2Fixture.WavKeys()));
        }

        private static string ReadSource(params string[] relativeParts)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), Path.Combine(relativeParts)), Encoding.UTF8);
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
