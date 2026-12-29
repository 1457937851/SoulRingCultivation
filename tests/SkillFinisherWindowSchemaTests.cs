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
    /// G21 削韧处决窗口 W3 · C3-2 片：schema 容器 + JSON 往返 + Extras 搬运 + 键序锁。
    ///
    /// 范围（本片只做 schema 层，运行时不接线）：
    ///   ① <see cref="SkillDefFinisherWindowV3"/> 的 5 字段契约与缺省（设计 §1.2 字段表）；
    ///   ② 线名词表**单源转调** SkillFinisherRules（C3-1），禁第二份枚举/词表（C3-1 §8 第 3 条）；
    ///   ③ JSON 解析/序列化（`{}`/缺失 ⇒ null ⇒ 旧行为；坏值不静默；子键序 Ordinal 升序）；
    ///   ④ Extras 旁路承接（防「写了没人调」）；
    ///   ⑤ 元数据 + TopLevelFieldNames 键序（environment → finisher_window → fixed_ring）。
    ///
    /// 不在本片：运行时注入（C3-3）、预算/lint/schema 词表（C3-4）、专用编辑器/Entries 移除（C3-5）。
    /// </summary>
    public sealed class SkillFinisherWindowSchemaTests
    {
        private const string Field = "finisher_window";

        private static SkillDefV3 Def()
        {
            return new SkillDefV3 { Kind = SkillDefKind.Active, SkillId = "CUST_FINISHER", WuhunId = "W01", Name = "处决测试" };
        }

        /// <summary>从整条定义序列化输出里抠出 finisher_window 对象原文（压掉空白，便于逐字比子键序）。</summary>
        private static string FinisherJson(string json)
        {
            Match m = Regex.Match(json, "\"finisher_window\"\\s*:\\s*(\\{[^{}]*\\})");
            Assert.True(m.Success, "序列化输出里找不到 finisher_window 对象：" + json);
            return Regex.Replace(m.Groups[1].Value, "\\s+", "");
        }

        // ============================================================================================
        // 一、键序锁（TopLevelFieldNames 位置）
        // ============================================================================================


        [Fact]
        public void TopLevel_IsStrictlyOrdinalAscending()
        {
            // 权威序的唯一判据：Ordinal 升序（与 SkillDefV3Json.Serialize 的 MiniJson.WriteObject 排序同源）。
            // 变异「新键插错位置」在这里也转红，不只靠相邻断言。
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
        public void Meta_SubFields_MatchFieldTableContract()
        {
            // 设计 §1.2 字段表：enabled(bool,false) / trigger(enum,staggered) / hp_threshold(float 0..1,0.3)
            // / multiplier(float [0.5,3.0],1.0) / cost(float ≥0,0)
            AssertSub("enabled", SkillDefValueType.Bool, "false", SkillDefControlKind.Toggle);
            AssertSub("trigger", SkillDefValueType.Enum, "staggered", SkillDefControlKind.Select);
            AssertSub("hp_threshold", SkillDefValueType.Float, "0.3", SkillDefControlKind.Number);
            AssertSub("multiplier", SkillDefValueType.Float, "1", SkillDefControlKind.Number);
            AssertSub("cost", SkillDefValueType.Float, "0", SkillDefControlKind.Number);
            // P2-3：execute（低于阈值即死；缺省 false = 旧行为）
            AssertSub("execute", SkillDefValueType.Bool, "false", SkillDefControlKind.Toggle);

            SkillDefFieldMeta hp = Sub("hp_threshold");
            Assert.Equal(0f, hp.RangeSpec.Min.Value);
            Assert.Equal(1f, hp.RangeSpec.Max.Value);

            // multiplier 值域单源 = SkillFinisherRules 常量（禁元数据另写 0.5/3.0 字面量）
            SkillDefFieldMeta mult = Sub("multiplier");
            Assert.Equal(SkillFinisherRules.MultiplierMin, mult.RangeSpec.Min.Value);
            Assert.Equal(SkillFinisherRules.MultiplierMax, mult.RangeSpec.Max.Value);

            // cost 只设下限（≥0），无上限
            SkillDefFieldMeta cost = Sub("cost");
            Assert.Equal(0f, cost.RangeSpec.Min.Value);
            Assert.False(cost.RangeSpec.Max.HasValue);

            // hp_threshold 缺省串与 Core 常量一致（文档↔常量锁：改常量不改元数据即红）
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold,
                float.Parse(hp.Default, CultureInfo.InvariantCulture));
            // multiplier 缺省 = 中性 1（= SkillFinisherRules.NeutralFactor）
            Assert.Equal(SkillFinisherRules.NeutralFactor,
                float.Parse(mult.Default, CultureInfo.InvariantCulture));
        }

        [Fact]
        public void Meta_TriggerAllowed_IsCoreVocabularySingleSource()
        {
            SkillDefFieldMeta trigger = Sub("trigger");
            var allowed = trigger.RangeSpec.Allowed;
            Assert.Equal(SkillFinisherRules.TriggerNames.Count, allowed.Count);
            for (int i = 0; i < allowed.Count; i++)
            {
                Assert.Equal(SkillFinisherRules.TriggerNames[i], allowed[i]); // 顺序敏感
            }
            // 与设计 §1.2 的三词闭集逐字一致
            Assert.Equal(new[] { "staggered", "low_hp", "either" }, new List<string>(allowed).ToArray());
        }

        [Fact]
        public void Meta_SubFieldNames_EqualSerializerKeySet()
        {
            // 双向对账：元数据里 finisher_window.* 的字段名集合 == 序列化器实际写出的子键集合。
            // 任一方向漏写（加了字段没加元数据 / 加了元数据没写 JSON）即红。
            var metaSubs = new List<string>();
            foreach (var m in SkillDefFieldMetaTable.All)
            {
                if (m.Field.StartsWith(Field + ".", StringComparison.Ordinal))
                    metaSubs.Add(m.Field.Substring(Field.Length + 1));
            }
            metaSubs.Sort(StringComparer.Ordinal);

            var w = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                HpThreshold = 0.3f,
                Multiplier = 1.5f,
                Cost = 2f
            };
            var def = Def();
            def.FinisherWindow = w;
            string json = FinisherJson(SkillDefV3Json.Serialize(def));

            var wireKeys = new List<string>();
            foreach (Match m in Regex.Matches(json, "\"([a-z_]+)\":"))
                wireKeys.Add(m.Groups[1].Value);
            wireKeys.Sort(StringComparer.Ordinal);

            Assert.Equal(metaSubs, wireKeys);
        }

        [Fact]
        public void Meta_HasChineseLabel()
        {
            // SkillForgeFieldLabelsTests 已有全表覆盖锁；此处显式钉名字，防将来被「原样回退」偷懒替换成英文键
            Assert.Equal("削韧处决窗口", SkillForgeFieldLabels.Field(Field));
            Assert.NotEqual(Field, SkillForgeFieldLabels.Field(Field + ".multiplier"));
        }

        // ============================================================================================
        // 三、JSON 往返（缺省 / 全值 / 越界 / 未知键 / 坏值）
        // ============================================================================================

        [Fact]
        public void Json_NullWindow_WritesEmptyObject_AndReadsBackNull()
        {
            var def = Def();
            Assert.Null(def.FinisherWindow); // 缺省零基线：没编辑就不落对象
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"finisher_window\":{}", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Null(back.FinisherWindow);
            // 往返幂等（SHA256 逐位稳定：空对象形态不因再序列化漂移）
            Assert.Equal(SkillDefV3Hash.ComputeSha256(back), SkillDefV3Hash.ComputeSha256(back));
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void Json_EmptyObject_ReadsAsNull()
        {
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize("{\"finisher_window\":{}}", out def, out error), error);
            Assert.Null(def.FinisherWindow);
        }

        [Fact]
        public void Json_MissingKey_ReadsAsNull()
        {
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize("{\"skill_id\":\"CUST_NOFIN\"}", out def, out error), error);
            Assert.Null(def.FinisherWindow); // 旧定义（现网 505 基线 + 12 自定义）逐位走旧行为
        }

        [Fact]
        public void Json_FullWindow_RoundTrip_PreservesAllSixFields()
        {
            var def = Def();
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.Either,
                HpThreshold = 0.25f,
                Multiplier = 2.5f,
                Cost = 3f,
                Execute = true
            };
            string json = SkillDefV3Json.Serialize(def);

            // 子键序锁（Ordinal 升序：cost < enabled < execute < hp_threshold < multiplier < trigger）
            Assert.Contains(
                "\"finisher_window\":{\"cost\":3,\"enabled\":true,\"execute\":true,\"hp_threshold\":0.25,\"multiplier\":2.5,\"trigger\":\"either\"}",
                json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back.FinisherWindow);
            Assert.True(back.FinisherWindow.Enabled);
            Assert.Equal(SkillFinisherTrigger.Either, back.FinisherWindow.Trigger);
            Assert.Equal(0.25f, back.FinisherWindow.HpThreshold);
            Assert.Equal(2.5f, back.FinisherWindow.Multiplier);
            Assert.Equal(3f, back.FinisherWindow.Cost);
            Assert.True(back.FinisherWindow.Execute);

            // 规范化幂等：再序列化与首次逐字相等 ⇒ SHA256 稳定（13 单联机指纹前置）
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void Json_EachField_IsIndependentlyParsed()
        {
            // 逐字段单读（防「只读了 enabled、其余落默认」的漏读）：每例只给一个键，断言该键真被消费。
            AssertWindow("{\"finisher_window\":{\"enabled\":true}}", w => Assert.True(w.Enabled));
            AssertWindow("{\"finisher_window\":{\"trigger\":\"low_hp\"}}", w => Assert.Equal(SkillFinisherTrigger.LowHp, w.Trigger));
            AssertWindow("{\"finisher_window\":{\"hp_threshold\":0.5}}", w => Assert.Equal(0.5f, w.HpThreshold));
            AssertWindow("{\"finisher_window\":{\"multiplier\":2}}", w => Assert.Equal(2f, w.Multiplier));
            AssertWindow("{\"finisher_window\":{\"cost\":7.5}}", w => Assert.Equal(7.5f, w.Cost));
            AssertWindow("{\"finisher_window\":{\"execute\":true}}", w => Assert.True(w.Execute));
        }

        [Fact]
        public void Json_OutOfRangeNumbers_ArePreservedForRuntimeClampAndLint()
        {
            // 解析层**不做**值域钳（单源在 SkillFinisherRules / C3-4 lint）：静默改值会掩盖定义问题。
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(
                "{\"finisher_window\":{\"enabled\":true,\"hp_threshold\":2,\"multiplier\":5,\"cost\":-1}}",
                out def, out error), error);
            Assert.Equal(2f, def.FinisherWindow.HpThreshold);
            Assert.Equal(5f, def.FinisherWindow.Multiplier);
            Assert.Equal(-1f, def.FinisherWindow.Cost);
        }

        [Fact]
        public void Json_UnknownSubKey_IsSkipped()
        {
            // 前向兼容：新增子键（如将来 window 秒数）不得让旧解析器拒收整条定义
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(
                "{\"finisher_window\":{\"enabled\":true,\"future_key\":[1,2,{\"a\":null}]}}", out def, out error), error);
            Assert.True(def.FinisherWindow.Enabled);
            Assert.Equal(1f, def.FinisherWindow.Multiplier); // 未给 ⇒ 缺省中性
        }

        [Fact]
        public void Json_BadTrigger_FailsLoudly_WithFieldAndValue()
        {
            // 坏值范式：不静默降级成缺省档（否则 designer 写错 trigger 会得到「硬直」而非报错）；
            // 与 empower.window_type / environment.* 等枚举字段同款：整条定义拒收 + 错误串点名。
            SkillDefV3 def;
            string error;
            Assert.False(SkillDefV3Json.TryDeserialize("{\"finisher_window\":{\"trigger\":\"low_hp_typo\"}}", out def, out error));
            // 失败时 out def 是「已读部分的半成品」（仓内既有口径），但本键对象不得交出去：
            // 读到坏 trigger 即整体丢弃该对象 ⇒ def.FinisherWindow 仍为 null（不会留下半配置的窗口）。
            Assert.Null(def.FinisherWindow);
            Assert.Contains("finisher_window.trigger", error, StringComparison.Ordinal);
            Assert.Contains("low_hp_typo", error, StringComparison.Ordinal);
        }

        [Fact]
        public void Json_WrongType_FailsLoudly()
        {
            SkillDefV3 def;
            string error;
            Assert.False(SkillDefV3Json.TryDeserialize("{\"finisher_window\":{\"enabled\":\"yes\"}}", out def, out error));
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(SkillDefV3Json.TryDeserialize("{\"finisher_window\":{\"multiplier\":[1]}}", out def, out error));
            Assert.False(string.IsNullOrEmpty(error));

            // 整个对象位置写非对象（如数组）也必须拒收，不得当成「空配置」放行
            Assert.False(SkillDefV3Json.TryDeserialize("{\"finisher_window\":[]}", out def, out error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Json_BadValue_NeverSilentlyBecomesDefaultDefinition()
        {
            // 反例锁：坏 trigger 不得「成功 + 静默 staggered」（旧行为假绿源头）
            SkillDefV3 def;
            string error;
            bool ok = SkillDefV3Json.TryDeserialize("{\"finisher_window\":{\"trigger\":\"nope\"}}", out def, out error);
            Assert.False(ok);
            Assert.Null(def.FinisherWindow); // 绝不落一个“悄悄改成 staggered”的窗口
        }

        [Fact]
        public void Json_SerializeRejectsNaNFields()
        {
            // 与全仓序列化口径对称：NaN 不得串出（Fmt 拒绝）
            var def = Def();
            def.FinisherWindow = new SkillDefFinisherWindowV3 { Multiplier = float.NaN };
            Assert.Throws<ArgumentException>(() => SkillDefV3Json.Serialize(def));

            def.FinisherWindow = new SkillDefFinisherWindowV3 { HpThreshold = float.PositiveInfinity };
            Assert.Throws<ArgumentException>(() => SkillDefV3Json.Serialize(def));
        }

        [Fact]
        public void Json_TriggerWire_AcceptedCaseInsensitively_ByCoreSingleSource()
        {
            // 转调 Core TryParse 的口径：归一 Trim + 小写（既有 TryParse 家族同款）
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize("{\"finisher_window\":{\"trigger\":\"  LOW_HP  \"}}", out def, out error), error);
            Assert.Equal(SkillFinisherTrigger.LowHp, def.FinisherWindow.Trigger);
        }

        // ============================================================================================
        // 四、Extras 搬运（防「写了没人调」）
        // ============================================================================================

        [Fact]
        public void Extras_Capture_CarriesFinisherWindow()
        {
            var def = Def();
            def.FinisherWindow = new SkillDefFinisherWindowV3
            {
                Enabled = true,
                Trigger = SkillFinisherTrigger.LowHp,
                HpThreshold = 0.4f,
                Multiplier = 1.8f,
                Cost = 1.5f
            };
            var extras = SkillRuntimeExtras.Capture(def);
            Assert.NotNull(extras.FinisherWindow);
            Assert.Same(def.FinisherWindow, extras.FinisherWindow); // 引用承接（def 是唯一真源）
            Assert.True(extras.FinisherWindow.Enabled);
            Assert.Equal(SkillFinisherTrigger.LowHp, extras.FinisherWindow.Trigger);
            Assert.Equal(0.4f, extras.FinisherWindow.HpThreshold);
            Assert.Equal(1.8f, extras.FinisherWindow.Multiplier);
            Assert.Equal(1.5f, extras.FinisherWindow.Cost);
            Assert.False(extras.IsDefault);
        }

        [Fact]
        public void Extras_DefaultDef_HasNullWindow_AndIsDefault()
        {
            var extras = SkillRuntimeExtras.Capture(new SkillDefV3());
            Assert.Null(extras.FinisherWindow);
            Assert.True(extras.IsDefault);
        }

        [Fact]
        public void Extras_JsonRoundTrippedWindow_SurvivesToExtras()
        {
            // 端到端接缝：JSON → def → Extras（防「解析了但没搬」）
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(
                "{\"finisher_window\":{\"enabled\":true,\"trigger\":\"staggered\",\"multiplier\":1.25}}",
                out def, out error), error);
            var extras = SkillRuntimeExtras.Capture(def);
            Assert.NotNull(extras.FinisherWindow);
            Assert.Equal(1.25f, extras.FinisherWindow.Multiplier);
            Assert.False(extras.IsDefault);
        }

        [Fact]
        public void Extras_DeclaredButDisabled_CountsAsExtension()
        {
            // 如实登记的口径：IsDefault 只在「键是否存在」层面判（同 Gate/Environment）。
            // enabled=false 的定义仍是「已声明」——语义中性由 SkillFinisherRules 保证（因子位级 1.0f），
            // 不在此伪装成「未声明」（否则会掩盖 lint 面与设计师意图）。
            var def = Def();
            def.FinisherWindow = new SkillDefFinisherWindowV3 { Enabled = false, Multiplier = 1f };
            Assert.False(SkillRuntimeExtras.Capture(def).IsDefault);

            // 空对象（{} 反序列化）仍是缺省 = 旧行为
            SkillDefV3 parsed;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize("{\"finisher_window\":{}}", out parsed, out error), error);
            Assert.True(SkillRuntimeExtras.Capture(parsed).IsDefault);
        }

        // ============================================================================================
        // 五、容器 ↔ 规则接缝（防两套默认 / 防第二份公式）
        // ============================================================================================

        [Fact]
        public void Container_Defaults_EqualCoreDefaults()
        {
            var w = new SkillDefFinisherWindowV3();
            Assert.False(w.Enabled);
            Assert.Equal(SkillFinisherTrigger.Staggered, w.Trigger);
            Assert.Equal(SkillFinisherRules.DefaultHpThreshold, w.HpThreshold);
            Assert.Equal(SkillFinisherRules.NeutralFactor, w.Multiplier);
            Assert.Equal(0f, w.Cost);
        }

        [Fact]
        public void ContainerToRules_DisabledOrNeutral_StaysBitwiseOne()
        {
            // 缺省契约的端内算术面：容器 → SkillFinisherConfig → ResolveFactor
            var disabled = new SkillDefFinisherWindowV3 { Enabled = false, Multiplier = 3f };
            Assert.Equal(0x3F800000, BitConverter.SingleToInt32Bits(Resolve(disabled, true, 1f, 100f)));

            var neutral = new SkillDefFinisherWindowV3 { Enabled = true, Trigger = SkillFinisherTrigger.Staggered, Multiplier = 1f };
            Assert.Equal(0x3F800000, BitConverter.SingleToInt32Bits(Resolve(neutral, true, 1f, 100f)));

            var armed = new SkillDefFinisherWindowV3 { Enabled = true, Trigger = SkillFinisherTrigger.Staggered, Multiplier = 2f };
            Assert.Equal(2f, Resolve(armed, true, 100f, 100f));
            // 未触发（目标未硬直）仍中性
            Assert.Equal(0x3F800000, BitConverter.SingleToInt32Bits(Resolve(armed, false, 100f, 100f)));
        }

        [Fact]
        public void ContainerToRules_DirtyMultiplierFallsBackToNeutral()
        {
            // 容器层不做守卫（脏值原样存），消毒单源在 SkillFinisherRules
            var dirty = new SkillDefFinisherWindowV3 { Enabled = true, Multiplier = float.NaN };
            float factor = Resolve(dirty, true, 1f, 100f);
            Assert.Equal(0x3F800000, BitConverter.SingleToInt32Bits(factor));
            Assert.False(float.IsNaN(factor));
        }

        // ============================================================================================
        // 六、单源源码锁（枚举/词表恰一份；schema 文件不复制三词）
        // ============================================================================================

        [Fact]
        public void WireNames_AreSameInstanceAsCoreVocabulary()
        {
            // ReferenceEquals：钉死「转调」而非「复制同内容的两份数组」。复制一份内容相同的表会在这里红。
            Assert.Same(SkillFinisherRules.TriggerNames, SkillDefV3Wire.FinisherTriggerNames);
        }

        [Fact]
        public void WireConversions_AgreeWithCoreOnEverySample()
        {
            for (int i = 0; i < SkillFinisherRules.TriggerNames.Count; i++)
            {
                string wire = SkillFinisherRules.TriggerNames[i];
                SkillFinisherTrigger t;
                Assert.True(SkillDefV3Wire.TryParseFinisherTrigger(wire, out t), wire);
                Assert.Equal(wire, SkillDefV3Wire.FinisherTriggerToWire(t));

                // Core 与 Wire 出入口逐例一致（含归一/未知分支）
                SkillFinisherTrigger coreT;
                Assert.Equal(SkillFinisherRules.TryParseTrigger(wire, out coreT), SkillDefV3Wire.TryParseFinisherTrigger(wire, out coreT));
                Assert.Equal(SkillFinisherRules.TriggerToWire(coreT), SkillDefV3Wire.FinisherTriggerToWire(coreT));
            }

            SkillFinisherTrigger unknown;
            Assert.False(SkillDefV3Wire.TryParseFinisherTrigger("not_a_trigger", out unknown));
            Assert.Equal(SkillFinisherTrigger.Staggered, unknown); // 缺省 = staggered
            Assert.False(SkillDefV3Wire.TryParseFinisherTrigger(null, out unknown));
        }

        [Fact]
        public void SourceLock_EnumDefinedExactlyOnceInSrc()
        {
            // 防 C3-2 另建第二个 SkillFinisherTrigger 枚举（编译器会先报，但重构时可能改成同名不同文件）
            string srcRoot = Path.Combine(RepoRoot(), "src");
            int found = 0;
            foreach (string file in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string text = StripComments(FileText(file));
                if (text.Contains("enum SkillFinisherTrigger", StringComparison.Ordinal)) found++;
            }
            Assert.Equal(1, found);
        }

        [Fact]
        public void SourceLock_SchemaFileDoesNotCopyTriggerVocabulary()
        {
            // SkillDefV3.cs 里不得出现 G21 独有词 "low_hp" 字面量（三词表单源在 SkillFinisherRules）；
            // 同时必须真的转调（符号在案），防「删了复制表但也没转调」的空接。
            string src = StripComments(ReadSource("src/Core/SkillDefV3.cs"));
            Assert.DoesNotContain("\"low_hp\"", src, StringComparison.Ordinal);
            Assert.Contains("SkillFinisherRules.TriggerNames", src, StringComparison.Ordinal);
            Assert.Contains("SkillFinisherRules.TriggerToWire", src, StringComparison.Ordinal);
            Assert.Contains("SkillFinisherRules.TryParseTrigger", src, StringComparison.Ordinal);
        }

        [Fact]
        public void SourceLock_JsonFileHasBothDirectionsWired()
        {
            // 双向接线锁（写/读都在）：Serialize 侧有 finisher_window 键、反序列化侧有同名 case 分派
            string src = StripComments(ReadSource("src/Core/SkillDefV3Json.cs"));
            Assert.Contains("FinisherWindow(def.FinisherWindow)", src, StringComparison.Ordinal);
            Assert.Contains("case \"finisher_window\": return ReadFinisherWindow", src, StringComparison.Ordinal);
            // 读侧枚举匹配必须走 Wire 单源（禁 TryEnumFrom 另写一份比较）
            string body = SourceLockKit.ExtractMethodBodyCode(src, "private static bool ReadFinisherWindow");
            Assert.Contains("SkillDefV3Wire.TryParseFinisherTrigger", body, StringComparison.Ordinal);
            Assert.DoesNotContain("TryEnumFrom", body, StringComparison.Ordinal);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static float Resolve(SkillDefFinisherWindowV3 w, bool staggered, float hp, float maxHp)
        {
            // 容器 → 规则入参的唯一正确构造（C3-3 同款；Cost 不进运行时）
            var cfg = new SkillFinisherConfig(w.Enabled, w.Trigger, w.HpThreshold, w.Multiplier);
            return SkillFinisherRules.ResolveFactor(cfg, staggered, hp, maxHp);
        }

        private static void AssertWindow(string json, Action<SkillDefFinisherWindowV3> assert)
        {
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out def, out error), error);
            Assert.NotNull(def.FinisherWindow);
            assert(def.FinisherWindow);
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
