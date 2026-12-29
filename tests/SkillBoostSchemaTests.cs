using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 加成项 + 设计年份 **schema 面** xUnit 锁 —— 积分片 b · I2 甲 / C6 / R2 乙 / R7 / R8。
    //
    // 锁面（R7 逐条点名）：
    //   S1 条件序列化（C6）：boost_kind / boost_points / over_absorb_year 缺省**不写键** ⇒ 内置库序列化
    //      字节不变（零联机影响）。非缺省值写入后必现且往返等价。
    //   S2 boost_total 派生：**不在** TopLevelFieldNames、**不入** wire（禁死字段也禁虚假 wire）。
    //   S3 读侧词表门：boost_kind 词表外 ⇒ 反序列化失败（不静默降级成 none）。
    //   S4 元数据（SkillDefFieldMetaTable.All）：三键注册齐全、类型/缺省/控件种逐条锁。
    //   S5 控件（SkillForgeFieldControls）：三键都出控件，boost_kind = Select 且 7 个候选。
    //   S6 中文标签（G13）：三键中文非空不原样回退 + Select 显示值中文路由（wire 不变）。
    //   S7 内置 1082（零数据改动 + 哈希不变）：逐条缺省、序列化无 boost 键、往返哈希逐条恒等。
    //   S8 lint 覆盖面（SelfCheck）：带数值范围的新键必须被 CheckRange 清单覆盖（禁裸字段）。
    //
    // 纯只读（静态表 + 仓内 json 只读）⇒ 不挂 [Collection]。
    // ============================================================================================
    public class SkillBoostSchemaTests
    {
        private const string BoostKind = "boost_kind";
        private const string BoostPoints = "boost_points";
        private const string OverAbsorbYear = "over_absorb_year";
        private const string OwnerId = "owner_id";

        // D26（2026-12-17）：条件序列化键追加 owner_id（空 = 老定义不写键）
        private static readonly string[] s_conditional = { BoostKind, BoostPoints, OverAbsorbYear, OwnerId };

        // ---- S1 条件序列化 ----

        [Fact]
        public void S1_Defaults_EmitNoKeys()
        {
            var def = new SkillDefV3 { SkillId = "CUST_DEFAULT", Name = "缺省", Cd = 3f };
            string json = SkillDefV3Json.Serialize(def);
            for (int i = 0; i < s_conditional.Length; i++)
            {
                Assert.DoesNotContain("\"" + s_conditional[i] + "\":", json);
            }
        }

        [Fact]
        public void S1_NonDefault_RoundTrips()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_BOOST_RT",
                Name = "加成往返",
                BoostKind = SkillBoostKind.DotDuration,
                BoostPoints = 12.5f,
                OverAbsorbYear = 900000,
            };
            string json = SkillDefV3Json.Serialize(def);
            Assert.Contains("\"boost_kind\":\"dot_duration\"", json);
            Assert.Contains("\"boost_points\":", json);
            Assert.Contains("\"over_absorb_year\":", json);

            SkillDefV3 back;
            string error;
            Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), error);
            Assert.Equal(SkillBoostKind.DotDuration, back.BoostKind);
            Assert.Equal(12.5f, back.BoostPoints, 3);
            Assert.Equal(900000, back.OverAbsorbYear);
            // 往返再序列化逐字节稳定（哈希口径）
            Assert.Equal(json, SkillDefV3Json.Serialize(back));
            Assert.Equal(SkillDefV3Hash.ComputeSha256(def), SkillDefV3Hash.ComputeSha256(back));

            // 单值条件写：只写 kind 不写 points/year
            var onlyKind = new SkillDefV3 { SkillId = "CUST_KIND_ONLY", BoostKind = SkillBoostKind.Radius };
            string j2 = SkillDefV3Json.Serialize(onlyKind);
            Assert.Contains("\"boost_kind\":\"radius\"", j2);
            Assert.DoesNotContain("\"boost_points\":", j2);
            Assert.DoesNotContain("\"over_absorb_year\":", j2);
        }

        // ---- S2 boost_total 派生禁 wire ----

        [Fact]
        public void S2_BoostTotal_IsDerivedOnly_NeverWire()
        {
            for (int i = 0; i < SkillDefFieldMetaTable.TopLevelFieldNames.Count; i++)
            {
                Assert.NotEqual("boost_total", SkillDefFieldMetaTable.TopLevelFieldNames[i]);
            }
            SkillDefFieldMeta meta;
            Assert.False(SkillDefFieldMetaTable.TryGet("boost_total", out meta));
            Assert.False(SkillDefFieldMetaTable.IsConditionalTopLevel("boost_total"));

            // 派生行只活在五层 meta 表（面板自动行），且带「不入 wire」注记
            bool found = false;
            for (int i = 0; i < ForgeFieldMetaTable.All.Count; i++)
            {
                ForgeFieldMeta m = ForgeFieldMetaTable.All[i];
                if (m.Layer == ForgeFieldMetaTable.LayerCommon && m.Field == "boost_total")
                {
                    found = true;
                    Assert.Equal(ForgeControlKind.Hidden, m.Control);
                    Assert.Contains("wire", m.Notes ?? "");
                }
            }
            Assert.True(found, "五层 meta 表缺 boost_total 派生自动行");

            var def = new SkillDefV3 { SkillId = "CUST_TOTAL", BoostKind = SkillBoostKind.Damage, BoostPoints = 5f };
            Assert.DoesNotContain("\"boost_total\":", SkillDefV3Json.Serialize(def));
        }

        // ---- S3 读侧词表门 ----

        [Fact]
        public void S3_UnknownKindWire_Rejected()
        {
            const string json = "{\"skill_id\":\"CUST_BAD_BOOST\",\"boost_kind\":\"bigger_damage\"}";
            SkillDefV3 def;
            string error;
            Assert.False(SkillDefV3Json.TryDeserialize(json, out def, out error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.Contains("boost_kind", error);
        }

        // ---- S4 元数据逐条锁 ----

        [Fact]
        public void S4_FieldMeta_Registered()
        {
            SkillDefFieldMeta kind;
            Assert.True(SkillDefFieldMetaTable.TryGet(BoostKind, out kind));
            Assert.Equal(SkillDefValueType.Enum, kind.ValueType);
            Assert.Equal(SkillDefControlKind.Select, kind.ControlKind);
            Assert.Equal("none", kind.Default);
            Assert.True(kind.RangeSpec != null && kind.RangeSpec.Allowed != null);
            Assert.Equal(SkillBoostRules.WireNames.Count, kind.RangeSpec.Allowed.Count);

            SkillDefFieldMeta points;
            Assert.True(SkillDefFieldMetaTable.TryGet(BoostPoints, out points));
            Assert.Equal(SkillDefValueType.Float, points.ValueType);
            Assert.Equal(SkillDefControlKind.Number, points.ControlKind);
            Assert.Equal("0", points.Default);
            Assert.True(points.RangeSpec.HasNumericBounds);

            SkillDefFieldMeta year;
            Assert.True(SkillDefFieldMetaTable.TryGet(OverAbsorbYear, out year));
            Assert.Equal(SkillDefValueType.Int, year.ValueType);
            Assert.Equal(SkillDefControlKind.Number, year.ControlKind);
            Assert.Equal("0", year.Default);
            Assert.True(year.RangeSpec.HasNumericBounds);

            // 条件序列化闭集 = 四键（D26 追加 owner_id），且只改这一处（禁在测试/导出器里另排名单）
            Assert.Equal(4, SkillDefFieldMetaTable.ConditionalTopLevelFields.Count);
            for (int i = 0; i < s_conditional.Length; i++)
            {
                Assert.True(SkillDefFieldMetaTable.IsConditionalTopLevel(s_conditional[i]));
            }
            Assert.False(SkillDefFieldMetaTable.IsConditionalTopLevel("dmg_scale"));
        }

        // ---- S5 控件面 ----

        [Fact]
        public void S5_FieldControls_Produced()
        {
            SkillDefFieldMeta meta;

            Assert.True(SkillDefFieldMetaTable.TryGet(BoostKind, out meta));
            SkillForgeControl kindControl = SkillForgeFieldControls.BuildControl(meta, "none");
            Assert.Equal(SkillDefControlKind.Select, kindControl.ControlKind);
            Assert.Equal(7, kindControl.Options.Count);          // none + 6 选 1
            Assert.Contains("damage", (IEnumerable<string>)kindControl.Options);
            Assert.Equal("额外强化项", kindControl.Label);   // 基础卡文案批新标签（按新口径同步）

            Assert.True(SkillDefFieldMetaTable.TryGet(BoostPoints, out meta));
            SkillForgeControl pointsControl = SkillForgeFieldControls.BuildControl(meta, "0");
            Assert.Equal(SkillDefControlKind.Number, pointsControl.ControlKind);
            Assert.Equal("投入积分数", pointsControl.Label);   // 基础卡文案批新标签（按新口径同步）

            Assert.True(SkillDefFieldMetaTable.TryGet(OverAbsorbYear, out meta));
            SkillForgeControl yearControl = SkillForgeFieldControls.BuildControl(meta, "0");
            Assert.Equal(SkillDefControlKind.Number, yearControl.ControlKind);
            Assert.Equal("超限年份", yearControl.Label);   // 基础卡文案批新标签（按新口径同步）

            // 三键不得落进「UI 隐藏名单」（C5 禁静默死字段）；也不得是常驻行
            for (int i = 0; i < s_conditional.Length; i++)
            {
                Assert.False(SkillForgeFieldLayering.IsHiddenInUi(s_conditional[i]), "新键被 UI 隐藏：" + s_conditional[i]);
                Assert.False(SkillForgeFieldLayering.IsPersistentTopLevel(s_conditional[i]));
                // 退役批·R2b：档位分层（IsVisibleIn/SkillForgeTier）已整删 ⇒ 收集层恒收（另由顶层收集测试覆盖）
                Assert.False(SkillForgeFieldLayering.IsReadOnlyDisplay(s_conditional[i]));
            }
        }

        // ---- S6 标签 + 显示值路由 ----

        [Fact]
        public void S6_Labels_Chinese_AndEnumDisplay()
        {
            // 基础卡文案批（FINAL-copy-spec §1）：三项改名 → 按新口径同步断言，不是放宽
            Assert.Equal("额外强化项", SkillForgeFieldLabels.Field(BoostKind));
            Assert.Equal("投入积分数", SkillForgeFieldLabels.Field(BoostPoints));
            Assert.Equal("超限年份", SkillForgeFieldLabels.Field(OverAbsorbYear));

            // Select 显示值走中文，wire 值不变（标签单源 SkillBoostRules.Label）
            Assert.Equal("伤害", SkillForgeFieldLabels.EnumValue(BoostKind, "damage"));
            Assert.Equal("召唤存续", SkillForgeFieldLabels.EnumValue(BoostKind, "summon_duration"));
            Assert.Equal("不选", SkillForgeFieldLabels.EnumValue(BoostKind, "none"));
            // 词表外原样回退（不静默吞掉）
            Assert.Equal("bogus", SkillForgeFieldLabels.EnumValue(BoostKind, "bogus"));
        }

        // ---- S7 内置 1082：零数据改动 + 哈希逐条不变 ----

        [Fact]
        public void S7_Builtin1082_NoBoostKeys_AndHashStable()
        {
            IReadOnlyList<SkillDefV3> defs = LoadShippedDefs();
            Assert.Equal(1562, defs.Count);

            int seen = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                SkillDefV3 def = defs[i];
                if (def == null || string.IsNullOrEmpty(def.SkillId)) continue;
                seen++;
                // 内置全缺省（C6：改动前也没有这三键）
                Assert.Equal(SkillBoostKind.None, def.BoostKind);
                Assert.Equal(0f, def.BoostPoints, 3);
                Assert.Equal(0, def.OverAbsorbYear);

                // 序列化里不得出现任何一个新键（字节不变 ⇒ 哈希不变、零联机影响）
                string json = SkillDefV3Json.Serialize(def);
                for (int k = 0; k < s_conditional.Length; k++)
                {
                    Assert.DoesNotContain("\"" + s_conditional[k] + "\":", json);
                }

                // 逐条哈希：往返恒等（条件键不改任何字节）
                SkillDefV3 back;
                string error;
                Assert.True(SkillDefV3Json.TryDeserialize(json, out back, out error), def.SkillId + "：" + error);
                Assert.Equal(SkillDefV3Hash.ComputeSha256(def), SkillDefV3Hash.ComputeSha256(back));
            }
            Assert.Equal(1562, seen);
        }

        // ---- S8 lint 覆盖（SelfCheck） ----

        [Fact]
        public void S8_SelfCheck_NoProblems()
        {
            IReadOnlyList<string> problems = SkillDefV3Lint.SelfCheck();
            Assert.True(problems.Count == 0, "SelfCheck 报问题：" + string.Join("；", problems));

            // 两个带数值范围的新键必须真在 CheckRange 清单里（否则顶层有界字段裸奔）
            bool pointsChecked = false, yearChecked = false;
            for (int i = 0; i < SkillDefV3Lint.CheckedRangeFields.Count; i++)
            {
                if (SkillDefV3Lint.CheckedRangeFields[i] == BoostPoints) pointsChecked = true;
                if (SkillDefV3Lint.CheckedRangeFields[i] == OverAbsorbYear) yearChecked = true;
            }
            Assert.True(pointsChecked, "boost_points 缺 CheckRange 覆盖");
            Assert.True(yearChecked, "over_absorb_year 缺 CheckRange 覆盖");
        }

        private static IReadOnlyList<SkillDefV3> LoadShippedDefs()
        {
            string path = Path.Combine(RepoRoot(), "data", "skill_baseline_v4.json");
            Assert.True(File.Exists(path), "找不到随包内置技能库: " + path);
            SkillBaselineLoadResult result = SkillBaselineFile.Load(path);
            Assert.True(result.Ok, "随包内置技能库必须可整份载入: " + result.Error);
            return result.Defs;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
