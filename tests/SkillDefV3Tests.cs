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
    /// 04a 片：SkillDefV3 定义模型骨架的 xUnit 契约。
    /// 覆盖：JSON 往返一致、规范化确定性、SHA256 稳定性（键序无关）、V2→V3 迁移（主动全量 505 + 被动全量 504）、
    /// 降型 TryCompile 基线代表行全过、G13 控件元数据齐全。
    /// </summary>
    public sealed class SkillDefV3Tests
    {
        private const string ActiveFile = "active_skill_defs.csv";
        private const string PassiveFile = "passive_skill_defs.csv";

        // ============================================================================================
        // JSON 规范化 / 哈希
        // ============================================================================================

        [Fact]
        public void Hash_IsKeyOrderIndependent()
        {
            var def = new SkillDefV3 { SkillId = "CUST_ORDER", Cd = 5f, Name = "键序" };
            string canonical = SkillDefV3Json.Serialize(def);
            string h1 = SkillDefV3Hash.ComputeSha256(def);

            // 手写键序打乱的等价 JSON（内容一致、键序不同、其余走默认）
            string scrambled = "{\"dmg_scale\":1,\"name\":\"键序\",\"cd\":5,\"skill_id\":\"CUST_ORDER\"}";
            SkillDefV3 parsed;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(scrambled, out parsed, out error), error);

            string normalized = SkillDefV3Json.Serialize(parsed);
            Assert.Equal(canonical, normalized);
            Assert.Equal(h1, SkillDefV3Hash.ComputeSha256(parsed));
        }

        [Fact]
        public void Serialized_Json_Contains_All_TopLevelKeys()
        {
            var def = new SkillDefV3();
            string json = SkillDefV3Json.Serialize(def);
            foreach (string name in SkillDefFieldMetaTable.TopLevelFieldNames)
            {
                // 积分片 b（C6）：条件序列化键（boost_kind/boost_points/over_absorb_year；D26 追加 owner_id）缺省**不写键**
                // ⇒ 缺省态必须缺席（下面另有明确反锁），其余顶层键必须全在。
                if (SkillDefFieldMetaTable.IsConditionalTopLevel(name))
                {
                    Assert.DoesNotContain("\"" + name + "\":", json);
                    continue;
                }
                Assert.Contains("\"" + name + "\":", json);
            }
            // 条件键闭集不得「空名单蒙混」：至少覆盖 4 个拍板键（R7/R8 三键 + D26 owner_id）
            Assert.Equal(4, SkillDefFieldMetaTable.ConditionalTopLevelFields.Count);
        }


        [Fact]
        public void Serialize_RejectsNaN()
        {
            var def = new SkillDefV3 { Cd = float.NaN };
            Assert.Throws<ArgumentException>(() => SkillDefV3Json.Serialize(def));
        }

        [Fact]
        public void Serialize_RejectsInfinity()
        {
            var def = new SkillDefV3 { Volume = float.PositiveInfinity };
            Assert.Throws<ArgumentException>(() => SkillDefV3Json.Serialize(def));
        }

        [Fact]
        public void Serialize_Float_R_Format_Roundtrips()
        {
            var def = new SkillDefV3 { Cd = 0.1f, Weight = 1.5f };
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"cd\":0.1", json);
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(0.1f, back.Cd);
            Assert.Equal(1.5f, back.Weight);
        }

        // ============================================================================================
        // G13 控件元数据
        // ============================================================================================


        [Fact]
        public void Metadata_NoDuplicateFields()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var meta in SkillDefFieldMetaTable.All)
            {
                Assert.True(seen.Add(meta.Field), "控件元数据字段名重复：" + meta.Field);
            }
        }



        // ============================================================================================
        // M8-04c 语义扩展字段：往返 + 迁移默认
        // ============================================================================================

        // ============================================================================================
        // M8-R4-c / C32：控制递减 schema 预留（默认关，运行时消费未实装，拍板后置）
        // ============================================================================================

        [Fact]
        public void ControlDr_DefaultOff_SerializesEmptyAndReadsBackNull()
        {
            // 缺省零变化：未配置 ⇒ `{}`（与其它语义扩展组同口径），反序列化回 null，往返幂等
            var def = new SkillDefV3 { SkillId = "CUST_DR_DEF", Name = "默认关" };
            Assert.Null(def.ControlDr);

            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"control_dr\":{}", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Null(back.ControlDr);
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void ControlDr_Roundtrip_PreservesAllFourKeys()
        {
            var def = new SkillDefV3 { SkillId = "CUST_DR", Name = "递减" };
            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 0.25f, Window = 8f, ImmuneAt = 4 };

            string json = SkillDefV3Json.Serialize(def);
            // 四键全出且 Ordinal 升序（enabled < immune_at < ratio < window）
            Assert.Contains("\"control_dr\":{\"enabled\":true,\"immune_at\":4,\"ratio\":0.25,\"window\":8}", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back.ControlDr);
            Assert.True(back.ControlDr.Enabled);
            Assert.Equal(0.25f, back.ControlDr.Ratio);
            Assert.Equal(8f, back.ControlDr.Window);
            Assert.Equal(4, back.ControlDr.ImmuneAt);
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        [Fact]
        public void ControlDr_EmptyObject_ReadsAsNull()
        {
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize("{\"control_dr\":{}}", out def, out error), error);
            Assert.Null(def.ControlDr);
        }

        [Fact]
        public void ControlDr_NoBudgetImpact()
        {
            var def = new SkillDefV3 { Kind = SkillDefKind.Active, DmgScale = 1f, SkillId = "CUST_DR_BUDGET", Name = "只schema" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Params["scale"] = "1.5";
            def.CostSpirit = 5f;
            float before = SkillForgeBudget.Estimate(def).Total;

            def.ControlDr = new SkillDefControlDrV3 { Enabled = true, Ratio = 0.5f, Window = 6f, ImmuneAt = 3 };
            Assert.Equal(before, SkillForgeBudget.Estimate(def).Total, 3);
        }

        [Fact]
        public void ControlDr_Migrated505Rows_AllDefaultOff()
        {
            // 迁移器零变化：505 主动行迁移出的定义一律不带 control_dr（缺省关），序列化恒为 `{}`
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                var def = SkillDefV3Migrator.FromActiveRowV2(rows[i]);
                Assert.Null(def.ControlDr);
                Assert.Contains("\"control_dr\":{}", SkillDefV3Json.Serialize(def));
            }
        }

        [Fact]
        public void ChannelDrainCurve_Migrated505Rows_NeverDeclareCurve()
        {
            // C10 零变化仪器：存量 505 行迁移出的定义既无引导时长也无 drain 曲线
            // ⇒ SkillForgeBudget 新增的曲线倍率恒为 1（与旧行为逐字节相同，不靠口供）
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                var def = SkillDefV3Migrator.FromActiveRowV2(rows[i]);
                Assert.NotNull(def.Channel);
                Assert.Equal(0f, def.Channel.Duration);
                Assert.Equal(0f, def.Channel.Drain.Rate);
                Assert.Equal(0f, def.Channel.Drain.Cap);
            }
        }

        [Fact]
        public void Semantic_PayloadCondition_Roundtrip_PurePredicate()
        {
            var def = new SkillDefV3 { SkillId = "CUST_COND", Name = "块级条件" };
            def.Payloads.Add(new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage });
            def.Payloads[0].Condition = new SkillDefConditionV3 { Kind = SkillDefConditionKind.Environment, Negate = true };
            def.Payloads[0].Condition.Params["weather"] = "storm";

            string json = SkillDefV3Json.Serialize(def);
            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.NotNull(back.Payloads[0].Condition);
            Assert.Equal(SkillDefConditionKind.Environment, back.Payloads[0].Condition.Kind);
            Assert.True(back.Payloads[0].Condition.Negate);
            Assert.Equal("storm", back.Payloads[0].Condition.Params["weather"]);
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
        }

        // ============================================================================================
        // V2 → V3 迁移 + 降型 TryCompile
        // ============================================================================================

        [Fact]
        public void Migrate_Active_Downcast_Roundtrip_IsLossless_All505()
        {
            var rows = LoadActiveRows();
            Assert.Equal(505, rows.Count);

            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                Assert.Equal(SkillDefKind.Active, def.Kind);
                Assert.Equal(row.SkillId, def.SkillId);

                ActiveSkillRowV2 back;
                string error;
                Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out back, out error), row.SkillId + ": " + error);

                Assert.Equal(row.SkillId, back.SkillId);
                Assert.Equal(row.WuhunId, back.WuhunId);
                Assert.Equal(row.Slot, back.Slot);
                Assert.Equal(row.School, back.School);
                Assert.Equal(row.NameBase, back.NameBase);
                Assert.Equal(row.DisplayDesc, back.DisplayDesc);
                Assert.Equal(row.TemplateRef, back.TemplateRef);
                Assert.Equal(row.Cd, back.Cd);
                Assert.Equal(row.SpiritCost, back.SpiritCost);
                Assert.Equal(row.SpiritDrainPerSec, back.SpiritDrainPerSec);
                Assert.Equal(row.DmgScale, back.DmgScale);
                Assert.Equal(row.Targeting, back.Targeting);
                Assert.Equal(row.Delivery, back.Delivery);
                Assert.Equal(row.SpecialHandler, back.SpecialHandler);
                AssertDictEqual(row.TargetParams, back.TargetParams);
                AssertDictEqual(row.DeliveryParams, back.DeliveryParams);
                AssertPayloadsEqual(row.Payloads, back.Payloads);
            }
        }

        [Fact]
        public void Migrate_Active_Downcast_TryCompile_All505_Pass()
        {
            var rows = LoadActiveRows();
            int compiled = 0;
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromActiveRowV2(row);
                SkillPrimitivePlan plan;
                string error;
                Assert.True(SkillDefV3Downcast.TryCompile(def, out plan, out error),
                    row.SkillId + " 降型编译失败：" + error);
                Assert.NotNull(plan);
                compiled++;
            }
            Assert.Equal(505, compiled);
        }

        [Fact]
        public void Migrate_Passive_All504_Pass()
        {
            var rows = LoadPassiveRows();
            Assert.Equal(504, rows.Count);
            foreach (var row in rows)
            {
                SkillDefV3 def = SkillDefV3Migrator.FromPassiveRowV2(row);
                Assert.Equal(SkillDefKind.Passive, def.Kind);
                Assert.Equal(row.SkillId, def.SkillId);
                Assert.Equal(row.Mode, def.PassiveMode);
                Assert.Equal(row.Trigger, def.PassiveTrigger);
            }
        }

        [Fact]
        public void Migrate_Dispatch_Active_V2_Pass()
        {
            var row = LoadActiveRows()[0];
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Migrator.TryMigrateActive(2, row, out def, out error), error);
            Assert.NotNull(def);
            Assert.Equal(row.SkillId, def.SkillId);
        }

        [Fact]
        public void Migrate_Dispatch_Active_UnknownVersion_Rejects()
        {
            var row = LoadActiveRows()[0];
            SkillDefV3 def;
            string error;
            Assert.False(SkillDefV3Migrator.TryMigrateActive(1, row, out def, out error));
            Assert.Null(def);
            Assert.Contains("DefVersion", error);
        }

        [Fact]
        public void Migrate_Dispatch_Active_NullRow_Rejects()
        {
            SkillDefV3 def;
            string error;
            Assert.False(SkillDefV3Migrator.TryMigrateActive(2, null, out def, out error));
            Assert.Null(def);
        }

        [Fact]
        public void Migrate_Dispatch_Passive_V2_Pass()
        {
            var row = LoadPassiveRows()[0];
            SkillDefV3 def;
            string error;
            Assert.True(SkillDefV3Migrator.TryMigratePassive(2, row, out def, out error), error);
            Assert.NotNull(def);
            Assert.Equal(SkillDefKind.Passive, def.Kind);
        }

        [Fact]
        public void Migrate_Dispatch_Passive_UnknownVersion_Rejects()
        {
            var row = LoadPassiveRows()[0];
            SkillDefV3 def;
            string error;
            Assert.False(SkillDefV3Migrator.TryMigratePassive(3, row, out def, out error));
            Assert.Null(def);
            Assert.Contains("DefVersion", error);
        }

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static SkillDefV3 BuildFixtureDef()
        {
            return new SkillDefV3 { SkillId = "CUST_FIX", Name = "夹具", Cd = 3.5f };
        }

        private const string FixtureCanonicalJson =
            "{\"acquire_mode\":\"random\",\"anim_spec\":\"\",\"author\":\"\",\"cast_queue\":{},\"cd\":3.5,\"chance\":1," +
            "\"channel\":{\"drain\":{\"cap\":0,\"kind\":\"linear\",\"rate\":0},\"duration\":0,\"min\":0,\"move_policy\":\"locked\",\"move_slow_mult\":0,\"release_mode\":\"on_release\",\"release_on_interrupt\":false,\"turn_policy\":\"none\"}," +
            "\"charges\":1,\"clamp_profile\":\"\",\"combo_window\":{},\"control_dr\":{},\"cooldown_group\":\"\",\"cost_hp\":0,\"cost_item\":{\"count\":0,\"prefab\":\"\"},\"cost_spirit\":0,\"cost_stamina\":0," +
            "\"def_version\":1,\"delivery\":\"instant\",\"delivery_params\":{},\"desc_auto\":true,\"display_desc\":\"\",\"dmg_scale\":1," +
            "\"empower\":{},\"empty_cast\":{},\"enabled\":true," +
            "\"environment\":{},\"finisher_window\":{},\"fixed_ring\":0,\"gate\":{},\"gcd\":false,\"icd\":0,\"icon\":\"\",\"interrupt_matrix\":[]," +
            "\"min_ring\":1,\"min_year\":\"十年\",\"mode\":\"permanent\",\"modifiers\":[],\"name\":\"夹具\",\"passive_condition\":{},\"passive_effects\":{},\"passive_link\":{}," +
            "\"payloads\":[],\"phase_hooks\":[],\"pitch\":1,\"random_variant\":false,\"resource_convert\":{},\"school\":\"\",\"scope_tag\":\"\",\"segments\":{},\"shared_for\":[]," +
            "\"skill_id\":\"CUST_FIX\",\"slot\":0,\"slot_replace\":{},\"sound_key\":\"\",\"special_handler\":\"\"," +
            "\"spirit_drain_per_sec\":0,\"target_params\":{},\"targeting\":\"self\",\"template_ref\":\"\",\"toggle\":{},\"trigger\":\"none\"," +
            "\"true_body_variant\":{},\"type\":\"active\",\"variant_group\":\"\",\"vfx_color\":\"\",\"vfx_preset\":\"\",\"vfx_scale\":1,\"volume\":1," +
            "\"weapon_filter\":{},\"weight\":1,\"wuhun_id\":\"\",\"year_scale\":{}}";

        private static void AssertDictEqual(SkillParamMap expected, SkillParamMap actual)
        {
            Assert.Equal(expected == null ? 0 : expected.Count, actual == null ? 0 : actual.Count);
            if (expected == null) return;
            foreach (string key in expected.Keys)
            {
                Assert.Equal(expected.GetRaw(key), actual.GetRaw(key));
            }
        }

        private static void AssertPayloadsEqual(List<SkillPayloadSpec> expected, List<SkillPayloadSpec> actual)
        {
            Assert.Equal(expected == null ? 0 : expected.Count, actual == null ? 0 : actual.Count);
            if (expected == null) return;
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Equal(expected[i].Kind, actual[i].Kind);
                AssertDictEqual(expected[i].Params, actual[i].Params);
            }
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static List<ActiveSkillRowV2> LoadActiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText(ActiveFile), ActiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }

        private static List<PassiveSkillRowV2> LoadPassiveRows()
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParsePassiveCsv(ReadDataText(PassiveFile), PassiveFile, errors);
            Assert.Empty(errors);
            return rows;
        }
    }
}
