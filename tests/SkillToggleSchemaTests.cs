using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DouluoDalu;
using Xunit;

namespace DouluoDalu.Tests
{
    /// <summary>
    /// G45 通用 toggle 框架 · G27-C0 片：schema 容器 + JSON 往返 + Extras 搬运 + 元数据 + 键序。
    ///
    /// 范围（本片只做 schema 层，运行时零接线）：
    ///   ① <see cref="SkillDefToggleV3"/> 的 6 字段契约与缺省（设计 §2.1 字段表）；
    ///   ② 词表**单源复用**：drain_resource → <see cref="SkillResourceVocabulary"/>
    ///      （hp/spirit/stamina，与 heal_resource:resource= 同一真源，禁第二套三词表）；
    ///      off_payloads → 既有 payload 解析器 <c>ReadPayloadList</c> + 元数据 <c>AddPayloadSubfields</c>；
    ///   ③ JSON 解析/序列化（`{}`/缺失 ⇒ null ⇒ 旧行为；坏值报错不静默；子键序 Ordinal 升序）；
    ///   ④ Extras 旁路承接（防「写了没人调」）+ 缺省契约（Enabled=false 亦非「未声明」）；
    ///   ⑤ 元数据 + TopLevelFieldNames 键序（template_ref → toggle → trigger）。
    ///
    /// 不在本片：运行时状态机/账本/payload 执行/退 CD（C1）、预算项与 lint 码、专用编辑器与 Entries 移除、G43 状态位翻闸。
    /// </summary>
    public sealed class SkillToggleSchemaTests
    {
        private const string Field = "toggle";

        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_TOGGLE", WuhunId = "W01", Name = "开关测试" };
        }

        private static string ToggleJson(string json)
        {
            // 顶层 toggle 对象含嵌套（off_payloads[]），不能用 `\{[^{}]*\}` 抠；按花括号配对 + 跳过字符串字面量。
            int key = json.IndexOf("\"" + Field + "\":", StringComparison.Ordinal);
            Assert.True(key >= 0, "序列化输出里找不到 toggle 键：" + json);
            int open = json.IndexOf('{', key);
            Assert.True(open > key, "toggle 值不是对象：" + json);
            int depth = 0;
            bool inString = false;
            for (int i = open; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') { inString = true; continue; }
                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return Regex.Replace(json.Substring(open, i - open + 1), "\\s+", "");
                }
            }
            Assert.Fail("toggle 对象花括号不平衡：" + json);
            return "";
        }

        // ============================================================================================
        // 一、键序锁（TopLevelFieldNames 位置）
        // ============================================================================================

        [Fact]
        public void TopLevel_Toggle_SitsBetweenTemplateRefAndTrigger()
        {
            // Ordinal 锚：temp-late < to-ggle < tri-gger。用**相邻**断言（不是 Contains）：
            // 插错位置（如落到 true_body_variant 之后 / segments 之前）必红。
            var names = SkillDefFieldMetaTable.TopLevelFieldNames;
            int idx = IndexOf(names, Field);
            Assert.True(idx > 0 && idx < names.Count - 1, "toggle 不在顶层键表里或贴着边界");
            Assert.Equal("template_ref", names[idx - 1]);
            Assert.Equal("trigger", names[idx + 1]);
        }

        [Fact]
        public void TopLevel_IsStrictlyOrdinalAscending()
        {
            // 权威序的唯一判据：Ordinal 升序（与 SkillDefV3Json.Serialize 的 MiniJson.WriteObject 排序同源）。
            var names = SkillDefFieldMetaTable.TopLevelFieldNames;
            for (int i = 1; i < names.Count; i++)
            {
                Assert.True(StringComparer.Ordinal.Compare(names[i - 1], names[i]) < 0,
                    "顶层键序不是严格 Ordinal 升序：" + names[i - 1] + " → " + names[i]);
            }
        }

        [Fact]
        public void Serialize_TopLevelKeyOrder_MatchesMetaTable()
        {
            // 序列化实际输出顺序必须逐键等于权威表（防「表里加了、写的时候漏了/写错位置」）。
            string json = SkillDefV3Json.Serialize(new SkillDefV3());
            var names = SkillDefFieldMetaTable.TopLevelFieldNames;
            int cursor = 0;
            for (int i = 0; i < names.Count; i++)
            {
                // 条件序列化键（boost_kind/boost_points/over_absorb_year）：缺省不写键（C6 哈希锁定），按纪律跳过
                if (SkillDefFieldMetaTable.IsConditionalTopLevel(names[i])) continue;
                int at = json.IndexOf("\"" + names[i] + "\":", cursor, StringComparison.Ordinal);
                Assert.True(at >= 0, "序列化输出缺少或错序顶层键：" + names[i]);
                cursor = at + 1;
            }
        }

        [Fact]
        public void Serialize_DefaultDef_EmitsEmptyToggleObjectBetweenTemplateRefAndTrigger()
        {
            // 逐字相邻锁：缺省定义必须写出 `"template_ref":"","toggle":{},"trigger":"none"`
            // （键序 + `{}` 形态同时钉死；空对象 = 未配置 = 旧行为）
            string json = SkillDefV3Json.Serialize(new SkillDefV3());
            Assert.Contains("\"template_ref\":\"\",\"toggle\":{},\"trigger\":\"none\"", json);
        }

        // ============================================================================================
        // 二、元数据契约（G13：type / default / range / control_kind）
        // ============================================================================================

        [Fact]
        public void Meta_TopLevel_IsObjectGroupWithEmptyDefault()
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet(Field, out meta), "缺顶层元数据：" + Field);
            Assert.Equal(Field, meta.Field);
            Assert.Equal(SkillDefValueType.Object, meta.ValueType);
            Assert.Equal(SkillDefControlKind.Group, meta.ControlKind);
            Assert.Equal("{}", meta.Default);
        }

        [Fact]
        public void Meta_SubFields_MatchDesignFieldTable()
        {
            // 设计 §2.1 字段表：enabled(bool,false) / drain_per_sec(float ≥0,0) / drain_resource(enum,spirit) /
            // max_duration(float ≥0,0) / min_on(float ≥0,0) / off_cd_ratio(float [0,1],0) / off_payloads(array,[])
            AssertSub("enabled", SkillDefValueType.Bool, "false", SkillDefControlKind.Toggle);
            AssertSub("drain_per_sec", SkillDefValueType.Float, "0", SkillDefControlKind.Number);
            AssertSub("drain_resource", SkillDefValueType.Enum, "spirit", SkillDefControlKind.Select);
            AssertSub("max_duration", SkillDefValueType.Float, "0", SkillDefControlKind.Number);
            AssertSub("min_on", SkillDefValueType.Float, "0", SkillDefControlKind.Number);
            AssertSub("off_cd_ratio", SkillDefValueType.Float, "0", SkillDefControlKind.Number);
            AssertSub("off_payloads", SkillDefValueType.Array, "[]", SkillDefControlKind.Group);
        }

        [Fact]
        public void Meta_Defaults_EqualContainerFieldInitializers()
        {
            // 元数据缺省串必须等于容器字段初始值（改一处不改另一处即红）：缺省=旧行为是**双向**承诺。
            var t = new SkillDefToggleV3();
            Assert.False(t.Enabled);
            Assert.Equal(0f, t.DrainPerSec);
            Assert.Equal(SkillResourceKind.Spirit, t.DrainResource);
            Assert.Equal(0f, t.MaxDuration);
            Assert.Equal(0f, t.MinOnSeconds);
            Assert.Equal(0f, t.OffCdRatio);
            Assert.NotNull(t.OffPayloads);
            Assert.Empty(t.OffPayloads);

            Assert.Equal(t.Enabled ? "true" : "false", Sub("enabled").Default);
            Assert.Equal(0f, float.Parse(Sub("drain_per_sec").Default, CultureInfo.InvariantCulture));
            Assert.Equal(SkillResourceVocabulary.ToWire(t.DrainResource), Sub("drain_resource").Default);
            Assert.Equal(0f, float.Parse(Sub("max_duration").Default, CultureInfo.InvariantCulture));
            Assert.Equal(0f, float.Parse(Sub("min_on").Default, CultureInfo.InvariantCulture));
            Assert.Equal(0f, float.Parse(Sub("off_cd_ratio").Default, CultureInfo.InvariantCulture));
        }

        [Fact]
        public void Meta_DrainResourceAllowed_IsResourceVocabulary_OrderSensitive()
        {
            // 设计 §2.1「复用 SkillResourceVocabulary 三词」：逐项同序（顺序敏感），禁第二套词表。
            var allowed = Sub("drain_resource").RangeSpec.Allowed;
            var source = SkillResourceVocabulary.Names;
            Assert.Equal(source.Count, allowed.Count);
            for (int i = 0; i < source.Count; i++) Assert.Equal(source[i], allowed[i]);
            Assert.Equal(new[] { "hp", "spirit", "stamina" }, new List<string>(allowed).ToArray());
        }

        [Fact]
        public void Meta_Ranges_MatchDesignDomains()
        {
            // drain_per_sec / max_duration：只声明 ≥0（无上限；无限持续由 0 哨兵表达 + 后续 lint 黄披露预算低估）
            Assert.Equal(0f, Sub("drain_per_sec").RangeSpec.Min.Value);
            Assert.False(Sub("drain_per_sec").RangeSpec.Max.HasValue);
            Assert.Equal(0f, Sub("max_duration").RangeSpec.Min.Value);
            Assert.False(Sub("max_duration").RangeSpec.Max.HasValue);

            // off_cd_ratio：比例两端都封 [0,1]（Unit）；越界脏值钳制归 C1 规则层，元数据只声明设计值域
            Assert.Equal(0f, Sub("off_cd_ratio").RangeSpec.Min.Value);
            Assert.Equal(1f, Sub("off_cd_ratio").RangeSpec.Max.Value);
        }

        [Fact]
        public void Meta_SubFieldNames_EqualSerializerKeySet()
        {
            // 双向对账：元数据里 toggle.* 的**直接**子字段名集合 == 序列化器写出的 toggle 对象子键集合。
            // off_payloads 的更深处子字段（toggle.off_payloads.kind 等）由 AddPayloadSubfields 复用提供，
            // 不属于 toggle 对象自身的键，故按「首段」过滤。
            var metaSubs = new List<string>();
            foreach (var m in SkillDefFieldMetaTable.All)
            {
                if (!m.Field.StartsWith(Field + ".", StringComparison.Ordinal)) continue;
                string rest = m.Field.Substring(Field.Length + 1);
                if (rest.IndexOf('.') >= 0 || rest.IndexOf('[') >= 0) continue;
                metaSubs.Add(rest);
            }
            metaSubs.Sort(StringComparer.Ordinal);

            var def = Def();
            def.Toggle = new SkillDefToggleV3
            {
                Enabled = true,
                DrainPerSec = 2.5f,
                DrainResource = SkillResourceKind.Hp,
                MaxDuration = 8f,
                OffCdRatio = 0.5f,
                OffPayloads = new List<SkillDefPayloadV3> { new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage } }
            };
            string json = ToggleJson(SkillDefV3Json.Serialize(def));

            var wireKeys = new List<string>();
            // 只取深度 1 的键（off_payloads 内部键不算）
            int depth = 0;
            bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == '"') inString = false;
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    if (depth == 1)
                    {
                        int end = json.IndexOf('"', i + 1);
                        string key = json.Substring(i + 1, end - i - 1);
                        if (end + 1 < json.Length && json[end + 1] == ':') wireKeys.Add(key);
                        i = end;
                        inString = false;
                    }
                    continue;
                }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
            }
            wireKeys.Sort(StringComparer.Ordinal);

            Assert.Equal(metaSubs, wireKeys);
            Assert.Equal(7, wireKeys.Count);
        }

        [Fact]
        public void Meta_OffPayloadsSubfields_AreReusedNotDuplicated()
        {
            // 复用锁：off_payloads 的 12 个 payload 子字段必须由 AddPayloadSubfields 统一提供
            // （与 payloads[] / empower.attack_payload / empty_cast.fallback 同一份定义）。
            int payloadSubCount = 0;
            foreach (var m in SkillDefFieldMetaTable.All)
            {
                if (m.Field.StartsWith("payloads[].", StringComparison.Ordinal)) payloadSubCount++;
            }
            Assert.Equal(12, payloadSubCount);

            foreach (var m in SkillDefFieldMetaTable.All)
            {
                if (!m.Field.StartsWith("payloads[].", StringComparison.Ordinal)) continue;
                string suffix = m.Field.Substring("payloads[]".Length);
                SkillDefFieldMeta twin;
                Assert.True(SkillDefFieldMetaTable.TryGet(Field + ".off_payloads" + suffix, out twin),
                    "off_payloads 缺复用子字段：" + suffix);
                Assert.Equal(m.ValueType, twin.ValueType);
                Assert.Equal(m.Default, twin.Default);
                Assert.Equal(m.ControlKind, twin.ControlKind);
            }
        }

        [Fact]
        public void Meta_OffPayloadsKind_HasChineseEnumDisplay()
        {
            // AddPayloadSubfields 复用会带来 toggle.off_payloads.kind（Select）：中文化路由必须随同复用
            // （SkillForgeFieldLabels.EnumValue 的 payload-kind 后缀路由），否则全表锁必红。此处就近钉一条自护栏。
            var allowed = Sub("off_payloads.kind").RangeSpec.Allowed;
            Assert.True(allowed.Count > 0);
            foreach (string wire in allowed)
                Assert.NotEqual(wire, SkillForgeFieldLabels.EnumValue(Field + ".off_payloads.kind", wire));
            Assert.Equal("伤害", SkillForgeFieldLabels.EnumValue(Field + ".off_payloads.kind", "damage"));
        }

        [Fact]
        public void Meta_HasChineseLabel_AndEnumDisplays()
        {
            // SkillForgeFieldLabelsTests 有全表覆盖锁；此处显式钉名字，防将来被「原样回退」偷懒替换成英文键
            Assert.Equal("开关技", SkillForgeFieldLabels.Field(Field));
            foreach (string sub in new[] { "enabled", "drain_per_sec", "drain_resource", "max_duration", "min_on", "off_cd_ratio", "off_payloads" })
            {
                Assert.NotEqual(Field + "." + sub, SkillForgeFieldLabels.Field(Field + "." + sub));
            }

            // Select 子字段（drain_resource）三词都必须有中文显示，且与既有 Resource 词表同源
            foreach (string wire in SkillResourceVocabulary.Names)
                Assert.NotEqual(wire, SkillForgeFieldLabels.EnumValue(Field + ".drain_resource", wire));
            Assert.Equal("生命", SkillForgeFieldLabels.EnumValue(Field + ".drain_resource", "hp"));
            Assert.Equal("魂力", SkillForgeFieldLabels.EnumValue(Field + ".drain_resource", "spirit"));
            Assert.Equal("体力", SkillForgeFieldLabels.EnumValue(Field + ".drain_resource", "stamina"));
        }

        // ============================================================================================
        // 三、JSON 往返与容错（坏值报错拒收，禁静默全 0/NaN）
        // ============================================================================================

        [Fact]
        public void RoundTrip_FullFields_Preserved()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3
            {
                Enabled = true,
                DrainPerSec = 3.5f,
                DrainResource = SkillResourceKind.Stamina,
                MaxDuration = 12f,
                OffCdRatio = 0.25f,
                OffPayloads = new List<SkillDefPayloadV3>
                {
                    new SkillDefPayloadV3 { Kind = SkillPayloadKind.HealResource, Params = new Dictionary<string, string>(StringComparer.Ordinal) { { "resource", "hp" }, { "amount", "10" } } }
                }
            };

            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back.Toggle);
            Assert.True(back.Toggle.Enabled);
            Assert.Equal(3.5f, back.Toggle.DrainPerSec);
            Assert.Equal(SkillResourceKind.Stamina, back.Toggle.DrainResource);
            Assert.Equal(12f, back.Toggle.MaxDuration);
            Assert.Equal(0.25f, back.Toggle.OffCdRatio);
            Assert.Single(back.Toggle.OffPayloads);
            Assert.Equal(SkillPayloadKind.HealResource, back.Toggle.OffPayloads[0].Kind);
            Assert.Equal("hp", back.Toggle.OffPayloads[0].Params["resource"]);
            Assert.Equal("10", back.Toggle.OffPayloads[0].Params["amount"]);

            // 二次往返逐字节幂等（keys/序稳定）
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void RoundTrip_EveryDrainResource_WireStable()
        {
            foreach (string wire in SkillResourceVocabulary.Names)
            {
                var def = Def();
                def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainResource = (SkillResourceKind)Enum.Parse(typeof(SkillResourceKind), Capitalize(wire)) };
                string json = SkillDefV3Json.Serialize(def);
                Assert.Contains("\"drain_resource\":\"" + wire + "\"", json);
                SkillDefV3 back;
                string error;
                Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
                Assert.Equal(def.Toggle.DrainResource, back.Toggle.DrainResource);
            }
        }

        [Fact]
        public void Serialize_DefaultContainer_EmitsAllSevenSubKeysInOrdinalOrder()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3();
            string json = ToggleJson(SkillDefV3Json.Serialize(def));
            Assert.Equal("{\"drain_per_sec\":0,\"drain_resource\":\"spirit\",\"enabled\":false,\"max_duration\":0,\"min_on\":0,\"off_cd_ratio\":0,\"off_payloads\":[]}", json);
        }

        [Fact]
        public void Deserialize_MissingKey_LeavesNull()
        {
            // 键缺失 = 未配置 = 旧行为（与 `{}` 同口径）
            var json = "{\"skill_id\":\"X\",\"payloads\":[]}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.Null(def.Toggle);
        }

        [Fact]
        public void Deserialize_EmptyObject_LeavesNull_AndIsRoundTripIdempotent()
        {
            var json = "{\"skill_id\":\"X\",\"toggle\":{}}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.Null(def.Toggle);
            // 再序列化仍写 `{}`（幂等）
            Assert.Contains("\"toggle\":{}", SkillDefV3Json.Serialize(def));
        }

        [Fact]
        public void Deserialize_ExplicitDisabledToggle_IsNotNull()
        {
            // 显式 enabled=false 是「已声明但关闭」，不是「未声明」：容器保留，供 lint/编辑器看见；
            // 运行时短路口径 = extras.Toggle?.Enabled（见 Extras 段断言）。
            var json = "{\"skill_id\":\"X\",\"toggle\":{\"enabled\":false}}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.NotNull(def.Toggle);
            Assert.False(def.Toggle.Enabled);
        }

        [Fact]
        public void Deserialize_UnknownSubKey_Skipped()
        {
            // 前向兼容：未知子键跳过（不报错、不影响已知键解析）
            var json = "{\"skill_id\":\"X\",\"toggle\":{\"future_key\":{\"a\":[1,2]},\"enabled\":true,\"drain_per_sec\":4}}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.True(def.Toggle.Enabled);
            Assert.Equal(4f, def.Toggle.DrainPerSec);
        }

        [Theory]
        [InlineData("mana")]
        [InlineData("")]
        [InlineData("Spirit")]
        [InlineData("SPIRIT")]
        [InlineData("stamina ")]
        public void Deserialize_BadDrainResource_Rejected_WithFieldName(string wire)
        {
            // 闭集精确匹配（转调 SkillResourceVocabulary）：词表外/空串/大小写/尾空格一律报错拒收，
            // **禁**静默洗成缺省 spirit（那会让「写错」变成「静默改语义」）。
            var json = "{\"skill_id\":\"X\",\"toggle\":{\"enabled\":true,\"drain_resource\":\"" + wire + "\"}}";
            SkillDefV3 def;
            string error;
            Assert.False(SkillDefV3Json.TryDeserialize(json, out def, out error));
            Assert.NotNull(error);
            Assert.Contains("toggle.drain_resource", error);
            Assert.Contains(wire, error);
        }

        [Fact]
        public void Deserialize_NonObject_Rejected()
        {
            foreach (var bad in new[] { "3", "\"on\"", "true", "[1]", "null" })
            {
                var json = "{\"skill_id\":\"X\",\"toggle\":" + bad + "}";
                SkillDefV3 def;
                string error;
                Assert.False(SkillDefV3Json.TryDeserialize(json, out def, out error), "应拒收 toggle=" + bad);
                Assert.NotNull(error);
            }
        }

        [Fact]
        public void Deserialize_SubKeyTypeMismatch_Rejected()
        {
            // 类型不符（bool 位写字符串 / float 位写字符串）一律拒收，不静默回落 0
            foreach (var bad in new[]
            {
                "{\"enabled\":\"yes\"}",
                "{\"drain_per_sec\":\"fast\"}",
                "{\"max_duration\":[1]}",
                "{\"off_cd_ratio\":{}}",
                "{\"off_payloads\":{}}"
            })
            {
                var json = "{\"skill_id\":\"X\",\"toggle\":" + bad + "}";
                SkillDefV3 def;
                string error;
                Assert.False(SkillDefV3Json.TryDeserialize(json, out def, out error), "应拒收 " + bad);
                Assert.NotNull(error);
            }
        }

        [Fact]
        public void Deserialize_OutOfRangeNumbers_PassThroughUnclamped()
        {
            // 值域钳制**不在**读侧（设计 §4.1：钳端点归 C1 SkillToggleRules，标色归后续 lint）：
            // 读侧原样读取，保证「写错了能看见」而不是被静默洗白。
            var json = "{\"skill_id\":\"X\",\"toggle\":{\"enabled\":true,\"drain_per_sec\":-5,\"off_cd_ratio\":2.5}}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.Equal(-5f, def.Toggle.DrainPerSec);
            Assert.Equal(2.5f, def.Toggle.OffCdRatio);
        }

        [Fact]
        public void Deserialize_OffPayloads_UsesSharedPayloadParser()
        {
            // ① 空数组 ⇒ 空表；② 单个 `{}` 元素按既有 ReadPayloadList 口径返回空表（不造 null 元素）；
            // ③ 真 payload 走同一解析器（kind/params 解析口径与 payloads[] 逐字相同）。
            var json = "{\"skill_id\":\"X\",\"toggle\":{\"off_payloads\":[{\"kind\":\"apply_buff\",\"params\":{\"stat\":\"move_speed\",\"value\":\"10\"}}]}}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.Single(def.Toggle.OffPayloads);
            Assert.Equal(SkillPayloadKind.ApplyBuff, def.Toggle.OffPayloads[0].Kind);
            Assert.Equal("move_speed", def.Toggle.OffPayloads[0].Params["stat"]);

            var emptyJson = "{\"skill_id\":\"X\",\"toggle\":{\"off_payloads\":[]}}";
            SkillDefV3 defEmpty;
            string errorEmpty;
            Assert.True(SkillDefV3Json.TryDeserialize(emptyJson, out defEmpty, out errorEmpty), errorEmpty);
            Assert.Empty(defEmpty.Toggle.OffPayloads);

            // 注：`[{}, {...}]`（空元素后接真元素）在**共享** ReadPayloadList 里会因「跳过空元素后 list.Count 仍为 0
            // ⇒ 不再吃逗号」而报错——这是既有解析器口径（payloads[]/attack_payload/fallback 四处同款），
            // 不属本片（改它会动四个调用点的既有契约），已登记进报告遗留批。
            var skipOnlyJson = "{\"skill_id\":\"X\",\"toggle\":{\"off_payloads\":[{}]}}";
            SkillDefV3 defSkip;
            string errorSkip;
            Assert.True(SkillDefV3Json.TryDeserialize(skipOnlyJson, out defSkip, out errorSkip), errorSkip);
            Assert.Empty(defSkip.Toggle.OffPayloads);

            // 坏 payload kind 同样报错拒收（复用同一解析器 ⇒ 同一口径）
            var bad = "{\"skill_id\":\"X\",\"toggle\":{\"off_payloads\":[{\"kind\":\"nope\"}]}}";
            SkillDefV3 def2;
            string error2;
            Assert.False(SkillDefV3Json.TryDeserialize(bad, out def2, out error2));
            Assert.Contains("payload kind", error2);
        }

        [Fact]
        public void Serialize_DirtyDrainResource_Throws_NoSilentDowngrade()
        {
            // 外部直接改字段的越界枚举：序列化抛（与其它枚举同款），绝不静默降级成 spirit。
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainResource = (SkillResourceKind)99 };
            Assert.Throws<ArgumentOutOfRangeException>(() => SkillDefV3Json.Serialize(def));
        }

        [Fact]
        public void Serialize_SubKeyOrder_IsOrdinalAscending_AndDeterministic()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 1f, OffCdRatio = 1f };
            string a = ToggleJson(SkillDefV3Json.Serialize(def));
            string b = ToggleJson(SkillDefV3Json.Serialize(def));
            Assert.Equal(a, b); // 确定性

            string[] order = { "\"drain_per_sec\"", "\"drain_resource\"", "\"enabled\"", "\"max_duration\"", "\"off_cd_ratio\"", "\"off_payloads\"" };
            int cursor = -1;
            foreach (string k in order)
            {
                int at = a.IndexOf(k + ":", StringComparison.Ordinal);
                Assert.True(at > cursor, "子键序不是 Ordinal 升序：" + k + " → " + a);
                cursor = at;
            }
        }

        // ============================================================================================
        // 四、Extras 搬运（防「schema 写了、运行时收不到」）
        // ============================================================================================

        [Fact]
        public void Extras_Capture_TransfersReference()
        {
            var def = Def();
            def.Toggle = new SkillDefToggleV3 { Enabled = true, DrainPerSec = 2f, MaxDuration = 5f, OffCdRatio = 1f };
            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(def);
            Assert.Same(def.Toggle, extras.Toggle); // 引用承接（def 是唯一真源，不复制深层结构）
            Assert.False(extras.IsDefault);
        }

        [Fact]
        public void Extras_DeclaredButDisabled_IsNotDefault()
        {
            // 「已声明但 enabled=false」不伪装成「未声明」（同 FinisherWindow/ComboWindow 口径）：
            // 运行时短路口径是 extras.Toggle?.Enabled，不是 extras.Toggle == null。
            var def = Def();
            def.Toggle = new SkillDefToggleV3();
            Assert.False(def.Toggle.Enabled);
            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(def);
            Assert.NotNull(extras.Toggle);
            Assert.False(extras.IsDefault);
        }

        [Fact]
        public void Extras_DefaultDef_IsDefaultTrue_AndToggleNull()
        {
            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(Def());
            Assert.Null(extras.Toggle);
            Assert.True(extras.IsDefault); // 缺省 = 旧行为
            Assert.Null(new SkillRuntimeExtras().Toggle);
            Assert.True(new SkillRuntimeExtras().IsDefault);
        }

        [Fact]
        public void Extras_CaptureNull_NoThrow()
        {
            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(null);
            Assert.NotNull(extras);
            Assert.Null(extras.Toggle);
            Assert.True(extras.IsDefault);
        }

        [Fact]
        public void Extras_CarriesParsedDefinition_EndToEnd()
        {
            // 端到端缺环锁：JSON → def.Toggle → Extras.Toggle（三处任一处漏搬即红）
            var json = "{\"skill_id\":\"X\",\"toggle\":{\"enabled\":true,\"drain_per_sec\":7.5,\"drain_resource\":\"hp\",\"max_duration\":3,\"off_cd_ratio\":0.5}}";
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            SkillRuntimeExtras extras = SkillRuntimeExtras.Capture(def);
            Assert.NotNull(extras.Toggle);
            Assert.True(extras.Toggle.Enabled);
            Assert.Equal(7.5f, extras.Toggle.DrainPerSec);
            Assert.Equal(SkillResourceKind.Hp, extras.Toggle.DrainResource);
            Assert.Equal(3f, extras.Toggle.MaxDuration);
            Assert.Equal(0.5f, extras.Toggle.OffCdRatio);
            Assert.Empty(extras.Toggle.OffPayloads);
        }

        // ============================================================================================
        // 五、单源源码锁（词表恰一份；payload 子字段复用；容器不写第二份钳制）
        // ============================================================================================

        [Fact]
        public void SourceLock_JsonFileHasBothDirectionsWired()
        {
            string src = StripComments(ReadSource("src/Core/SkillDefV3Json.cs"));
            Assert.Contains("Toggle(def.Toggle)", src, StringComparison.Ordinal);
            Assert.Contains("case \"toggle\": return ReadToggle", src, StringComparison.Ordinal);
            Assert.Contains("def.Toggle = t;", src, StringComparison.Ordinal);
            Assert.Contains("def.Toggle = null;", src, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_ReadToggle_UsesClosedSetVocabulary_AndSharedPayloadList()
        {
            string src = StripComments(ReadSource("src/Core/SkillDefV3Json.cs"));
            string body = SourceLockKit.ExtractMethodBodyCode(src, "private static bool ReadToggle");
            Assert.Contains("SkillResourceVocabulary.Names", body, StringComparison.Ordinal);
            Assert.Contains("SkillResourceVocabulary.ToWire", body, StringComparison.Ordinal);
            Assert.Contains("ReadPayloadList", body, StringComparison.Ordinal); // 复用既有解析器，禁第二套
            // 读侧零线名字面量（三词只能经词表转调出来）
            Assert.DoesNotContain("\"hp\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("\"spirit\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("\"stamina\"", body, StringComparison.Ordinal);
            // 读侧零钳制（值域钳制归 C1 规则层）
            Assert.DoesNotContain("Math.", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Clamp", body, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_Writer_UsesSingleSourceVocabulary()
        {
            string src = StripComments(ReadSource("src/Core/SkillDefV3Json.cs"));
            string writer = SourceLockKit.ExtractMethodBodyCode(src, "private static string Toggle");
            Assert.Contains("SkillResourceVocabulary.ToWire", writer, StringComparison.Ordinal);
            Assert.Contains("Payloads(t.OffPayloads)", writer, StringComparison.Ordinal);
            Assert.DoesNotContain("\"hp\"", writer, StringComparison.Ordinal);
            Assert.DoesNotContain("\"spirit\"", writer, StringComparison.Ordinal);
            Assert.DoesNotContain("\"stamina\"", writer, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_SchemaContainerDoesNotWriteSecondClamp()
        {
            // 容器是纯 schema：钳制/消毒/算术单源归 C1 SkillToggleRules。类体里出现 Math./Clamp/Sanitize 即红。
            string src = StripComments(ReadSource("src/Core/SkillDefV3.cs"));
            string body = SourceLockKit.ExtractBracedBlockAfter(src, "public sealed class SkillDefToggleV3", "容器类");
            Assert.DoesNotContain("Math.", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Clamp", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Sanitize", body, StringComparison.Ordinal);
            // 容器里零线名字面量（枚举值只能经词表转换出来）
            Assert.DoesNotContain("\"hp\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("\"spirit\"", body, StringComparison.Ordinal);
            Assert.DoesNotContain("\"stamina\"", body, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_PayloadSubfieldsProvidedBySharedHelperOnly()
        {
            // off_payloads 的 payload 子字段不许手写第二份：schema 文件里不得出现 "toggle.off_payloads.kind" 等字面量，
            // 必须走 AddPayloadSubfields(list, "toggle.off_payloads")。
            string src = StripComments(ReadSource("src/Core/SkillDefV3.cs"));
            Assert.Contains("AddPayloadSubfields(list, \"toggle.off_payloads\")", src, StringComparison.Ordinal);
            Assert.DoesNotContain("\"toggle.off_payloads.kind\"", src, StringComparison.Ordinal);
            Assert.DoesNotContain("\"toggle.off_payloads.params\"", src, StringComparison.Ordinal);
            Assert.DoesNotContain("\"toggle.off_payloads.nested", src, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static string Capitalize(string wire)
        {
            if (string.IsNullOrEmpty(wire)) return "";
            return char.ToUpperInvariant(wire[0]) + wire.Substring(1);
        }

        private static SkillDefFieldMeta Sub(string sub)
        {
            SkillDefFieldMeta meta;
            Assert.True(SkillDefFieldMetaTable.TryGet(Field + "." + sub, out meta), "缺子字段元数据：" + sub);
            return meta;
        }

        private static void AssertSub(string sub, SkillDefValueType type, string def, SkillDefControlKind kind)
        {
            var meta = Sub(sub);
            Assert.Equal(type, meta.ValueType);
            Assert.Equal(def, meta.Default);
            Assert.Equal(kind, meta.ControlKind);
        }

        private static int IndexOf(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        private static string FileText(string path)
        {
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源文件：" + path);
            return FileText(path);
        }

        /// <summary>剔注释单源委托（tests/SourceLockKit.cs）：注释不进断言靶面，字符串字面量原文保留。</summary>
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
