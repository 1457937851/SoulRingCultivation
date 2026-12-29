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
    /// M8-11 refine#4（闸门 19856 阻断）xUnit：
    ///  P0 语义键单源 —— PayloadPlan.RawParams 承载效果块原文，编辑器直构的自定义技能（不进 CSV）六键必须生效；
    ///     改参数后必须刷新；缺省必须仍是旧行为；懒读 CSV 的生产路径必须零残留（源码锁）。
    ///  P1 种子生产消费 —— 添加行值预填单源；immune_window/first_tick_delay 0..60 区间 lint 红。
    /// </summary>
    public sealed class BuffSemanticsPlanSourceTests
    {
        // ============================================================================================
        // P0① PayloadPlan.RawParams：编译期承接效果块原文
        // ============================================================================================

        [Fact]
        public void PayloadPlan_CarriesRawParams_FromRowPayloads()
        {
            // R3a2：`reaction` 已删 ⇒ 原文逐键保留改用仍存活的 `stagger`（强类型字段）与 mark（语义键）
            var row = Row(SkillTargeting.EnemyCircleSelf, "radius=5", SkillDelivery.Instant, "",
                "damage:scale=1,stagger=1.5;apply_debuff:stat=slow,value=30,mark=leiyin");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            PayloadPlan dmg = PayloadOf(plan, SkillPayloadKind.Damage);
            PayloadPlan debuff = PayloadOf(plan, SkillPayloadKind.ApplyDebuff);

            // 原文逐键保留（不只是升成强类型字段的那几个）
            Assert.Equal("1.5", dmg.RawParams.GetRaw("stagger"));
            Assert.Equal("1", dmg.RawParams.GetRaw("scale"));
            Assert.Equal("leiyin", debuff.RawParams.GetRaw("mark"));
            Assert.Equal("30", debuff.RawParams.GetRaw("value"));
        }

        [Fact]
        public void PayloadPlan_RawParams_DefaultIsEmpty_LegacyZeroChange()
        {
            var row = Row(SkillTargeting.EnemyCircleSelf, "radius=5", SkillDelivery.Instant, "",
                "damage:scale=1");
            SkillPrimitivePlan plan;
            string error;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), error);

            PayloadPlan dmg = PayloadOf(plan, SkillPayloadKind.Damage);
            Assert.NotNull(dmg.RawParams);
            Assert.False(dmg.RawParams.Has("stack_mode"));
            Assert.False(dmg.RawParams.Has("reaction"));

            PayloadSemantics sem;
            Assert.True(PayloadSemantics.TryParse(dmg.RawParams, out sem, out error), error);
            Assert.True(sem.IsDefault); // 缺省 = 旧行为
        }

        // ============================================================================================
        // P0② 编辑器直构 Payloads（不进 CSV）→ 语义键生效（R3a2 后只剩 mark 一族）
        // ============================================================================================

        [Fact]
        public void EditorBuiltPayloads_NotInCsv_SemanticKeysTakeEffect()
        {
            var def = EditorDef();
            // 唯一存活语义键 mark（阈值走 max_stacks）落在真有消费点的种类上
            def.Payloads[2].Params["mark"] = "leiyin";
            def.Payloads[2].Params["max_stacks"] = "3";

            SkillPrimitivePlan plan = CompileFromDef(def);

            // 技能 id 不在 CSV 里 —— 这一条正是闸门 19856 阻断的场景（旧实现会静默全失效）
            Assert.StartsWith("CUST_", plan.SkillId);
            Assert.False(CsvHasSkillId(plan.SkillId), "本用例必须用「不在 CSV 里的自定义技能」才有证明力");

            Assert.Equal("leiyin", Parse(plan, 2).Mark.Name);
            Assert.Equal(3, Parse(plan, 2).Mark.Threshold);
            Assert.True(Parse(plan, 0).IsDefault);
            Assert.True(Parse(plan, 1).IsDefault);
        }

        [Fact]
        public void EditorBuiltPayloads_WithoutSemanticKeys_AreLegacyDefault()
        {
            var def = EditorDef();
            SkillPrimitivePlan plan = CompileFromDef(def);
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                Assert.True(Parse(plan, i).IsDefault, "payload #" + i + " 缺省应为旧行为");
            }
        }

        // ============================================================================================
        // P0② 改参数刷新：同一技能重新编译出不同原文 → 语义跟着变（缓存不得返回旧语义）
        // ============================================================================================

        [Fact]
        public void EditorBuiltPayloads_ChangedParams_RecompileYieldsNewSemantics()
        {
            var def = EditorDef();
            def.Payloads[2].Params["mark"] = "leiyin";
            def.Payloads[2].Params["max_stacks"] = "2";
            SkillPrimitivePlan before = CompileFromDef(def);
            Assert.Equal("leiyin", Parse(before, 2).Mark.Name);
            Assert.Equal(2, Parse(before, 2).Mark.Threshold);

            // 服主在编辑器里改引爆阈值（2 → 5）→ 重新编译
            def.Payloads[2].Params["max_stacks"] = "5";
            SkillPrimitivePlan after = CompileFromDef(def);
            Assert.Equal(5, Parse(after, 2).Mark.Threshold);

            // 原文换了才允许命中同一 cache key：引用不同 → 缓存必须重解析（源码锁见下一条）
            Assert.NotSame(before.Payloads[2].RawParams, after.Payloads[2].RawParams);
        }

        // ============================================================================================
        // P0② / P0③ 源码锁：语义解析读 plan.RawParams；缓存引用比对；有失效入口
        // ============================================================================================

        [Fact]
        public void Source_SemanticsReadFromPlanRawParams()
        {
            string src = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("PayloadSemanticsCache.Get(ctx.Plan.SkillId, i, p.RawParams)", src);
            // 缓存按「原文引用」比对：同 key 但原文换了必须重解析
            Assert.Contains("ReferenceEquals(cached.Source, source)", src);
            // 显式失效入口
            Assert.Contains("public static void ClearSemanticsCache()", src);
            Assert.Contains("public static void Clear()", src);
        }

        [Fact]
        public void Source_RegisteredOverrideKeptForRuntimeInjection()
        {
            // Register 保留给 12/13 运行时注册注入（行数据不落 CSV 的路径）
            string src = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.Contains("public static void Register(string skillId, IList<SkillParamMap> payloadParams)", src);
            Assert.Contains("SkillPayloadParamSource.GetRegistered(", src);
            Assert.Contains("?? planRawParams", src); // 未注册 → 回落 plan 原文
        }

        // ============================================================================================
        // P0⑤ 懒读 CSV 生产路径零残留（阻断根因不许复活）
        // ============================================================================================

        [Fact]
        public void Source_LazyCsvRead_HasNoResidue_InExecutor()
        {
            string src = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.DoesNotContain("active_skill_defs.csv", src);
            Assert.DoesNotContain("DataPaths.DataFile", src);
            Assert.DoesNotContain("ParseActiveCsv", src);
            Assert.DoesNotContain("TryDecodeUtf8", src);
            Assert.DoesNotContain("s_csvLoaded", src);
            Assert.DoesNotContain("EnsureCsvLoaded", src);
            // 也不许从别的入口偷偷吊回按技能 id 的全局表读取
            Assert.DoesNotContain("SkillPayloadParamSource.Get(skillId", src);
        }

        [Fact]
        public void Source_LazyCsvRead_HasNoResidue_Anywhere()
        {
            // 旁路源的指纹是「SkillPayloadParamSource 这个类型名本身」，全仓只许存在于 Executor 内的注册覆盖层。
            var offenders = new List<string>();
            string srcRoot = Path.Combine(RepoRoot(), "src");
            foreach (string path in Directory.GetFiles(srcRoot, "*.cs", SearchOption.AllDirectories))
            {
                string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
                if (text.IndexOf("SkillPayloadParamSource", StringComparison.Ordinal) < 0) continue;
                string rel = path.Substring(RepoRoot().Length).Replace(System.IO.Path.DirectorySeparatorChar, (char)47);
                if (rel.EndsWith("src/SkillPayloadExecutor.cs", StringComparison.Ordinal)) continue;
                offenders.Add(rel);
            }
            Assert.Empty(offenders);

            string executor = ReadSource("src/SkillPayloadExecutor.cs");
            Assert.DoesNotContain("s_csvLoaded", executor);
            Assert.DoesNotContain("EnsureCsvLoaded", executor);
            Assert.DoesNotContain("ParseActiveCsv", executor);
        }

        // ============================================================================================
        // P1 种子生产消费：添加行值预填单源
        // ============================================================================================

        [Fact]
        public void SeedValue_SingleSource_SemanticDefaults()
        {
            // R3a2：五键机制已删 ⇒ 它们的预填一律 null（键都不在了，谈不上缺省字面量）
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue("immune_window"));
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue("first_tick_delay"));
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue("stack_mode"));
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue("cleanse_tag"));
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue("reaction"));
            // 唯一存活语义键 mark 的正确种子 = 保持空（不落键 = 旧行为）
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue("mark"));

            // 普通键不参与
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue("scale"));
            Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue(null));
        }

        // 批 C P3c（撤专家 raw）：原 SeedValue_PanelPrefillsAddRowFromSingleSource **退役**——
        // 它锁的是「效果块添加参数行 / 投送字典加行」的预填单源（SeedPayloadAddRowValue / AddRowEnumValue /
        // ResolveAddValue / DraftValue）。这些行随旧字典编辑器整簇删除，面板不再预填任何「新键」。
        // 单源种子函数本身仍在 Core（SeedPayloadSemanticValue / SeedPayloadAddRowValue 的语义由本文件上一条锁覆盖），
        // 退役批删它们时上一条锁会先红一次。
        [Fact]
        public void SeedValue_NoAddRowPrefillEntryLeftInPanel()
        {
            string panel = SourceLockKit.StripComments(ReadSource("src/SkillForgePanel.cs"));
            Assert.DoesNotContain("SeedPayloadAddRowValue", panel);
            Assert.DoesNotContain("AddRowEnumValue", panel);
            Assert.DoesNotContain("ResolveAddValue", panel);
            // 注意 BuildRawInput 本身**仍在**（相位钩子行 / control_dr / 被动属性新增行都在用），
            // 撤掉的只是「用它在字典编辑器里现造任意参数行」那条路。
            Assert.DoesNotContain("BuildAddKeyValueRow", panel);
        }

        [Fact]
        public void SeedValue_SemanticSurfaceHasNoPrefillLeft()
        {
            // R3a2：语义种子表已空（唯一键 mark = 不落键）⇒ 任何语义键预填都必须为 null，
            // 面板「添加行」因此不会替作者编出已删键的字面量。
            foreach (string key in new[] { "immune_window", "first_tick_delay", "stack_mode", "cleanse_tag", "reaction", "mark" })
            {
                Assert.Null(SkillForgeEditing.SeedPayloadSemanticValue(key));
            }
            Assert.Empty(SkillForgeEditing.SeedPayloadSemanticDefaults());
        }

        // ============================================================================================
        // P1 lint 区间（immune_window / first_tick_delay 0..60）：R3a2 随键删，区间校验一并撤除
        // ============================================================================================

        // ============================================================================================
        // 辅助
        // ============================================================================================

        private static PayloadSemantics Parse(SkillPrimitivePlan plan, int index)
        {
            PayloadSemantics sem;
            string error;
            Assert.True(PayloadSemantics.TryParse(plan.Payloads[index].RawParams, out sem, out error), error);
            return sem;
        }

        private static PayloadPlan PayloadOf(SkillPrimitivePlan plan, SkillPayloadKind kind)
        {
            for (int i = 0; i < plan.Payloads.Count; i++)
            {
                if (plan.Payloads[i].Kind == kind) return plan.Payloads[i];
            }
            Assert.Fail("找不到 payload 种类 " + kind);
            return null;
        }

        private static SkillPrimitivePlan CompileFromDef(SkillDefV3 def)
        {
            ActiveSkillRowV2 row;
            SkillRuntimeExtras extras;
            string error;
            Assert.True(SkillDefV3Downcast.ToActiveRowV2(def, out row, out extras, out error), "降型失败：" + error);

            SkillPrimitivePlan plan;
            Assert.True(SkillPrimitivePlan.TryCompile(row, out plan, out error), "编译失败：" + error);
            return plan;
        }

        /// <summary>编辑器直构：payload 顺序 = damage / apply_buff / apply_debuff / dot（与六键消费点一一对应）。</summary>
        private static SkillDefV3 EditorDef()
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_EDITOR_SIX",
                WuhunId = "W01",
                Name = "编辑器直构",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";

            var damage = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            damage.Params["scale"] = "1";
            def.Payloads.Add(damage);

            var buff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyBuff };
            buff.Params["stat"] = "damage_pct";
            buff.Params["value"] = "10";
            buff.Params["duration"] = "5";
            def.Payloads.Add(buff);

            var debuff = new SkillDefPayloadV3 { Kind = SkillPayloadKind.ApplyDebuff };
            debuff.Params["stat"] = "slow";
            debuff.Params["value"] = "30";
            def.Payloads.Add(debuff);

            var dot = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Dot };
            dot.Params["scale"] = "0.5";
            dot.Params["duration"] = "3";
            def.Payloads.Add(dot);

            return def;
        }

        private static SkillDefV3 DefWithPayloadParam(string key, string value)
        {
            var def = new SkillDefV3
            {
                SkillId = "CUST_LINT_RANGE",
                WuhunId = "W01",
                Name = "区间",
                School = "强攻",
                Targeting = SkillTargeting.EnemyCircleSelf,
                Delivery = SkillDelivery.Instant,
            };
            def.TargetParams["radius"] = "5";
            var payload = new SkillDefPayloadV3 { Kind = SkillPayloadKind.Damage };
            payload.Params["scale"] = "1";
            payload.Params[key] = value;
            def.Payloads.Add(payload);
            return def;
        }

        private static bool CsvHasSkillId(string skillId)
        {
            var errors = new List<string>();
            var rows = SkillCsvV2Parser.ParseActiveCsv(ReadDataText("active_skill_defs.csv"), "active_skill_defs.csv", errors);
            Assert.Empty(errors);
            for (int i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].SkillId, skillId, StringComparison.Ordinal)) return true;
            }
            return false;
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
                SkillId = "CUST_ROW",
                WuhunId = "W01",
                Slot = 1,
                NameBase = "行",
                School = "强攻",
                Targeting = targeting,
                TargetParams = tp,
                Delivery = delivery,
                DeliveryParams = dp,
                Payloads = payloads
            };
        }

        private static string ReadDataText(string name)
        {
            string path = Path.Combine(RepoRoot(), "data", name);
            Assert.True(File.Exists(path), "找不到数据文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        private static string ReadSource(string relativePath)
        {
            string path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path), "找不到源码文件：" + path);
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path));
        }

        /// <summary>子串出现次数（计数锁用：两处同源调用少一处/改一处即红）。</summary>
        private static int CountOccurrences(string text, string needle)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(needle)) return 0;
            int count = 0, at = 0;
            while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                count++;
                at += needle.Length;
            }
            return count;
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
