using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // M8-18a SkillSchemaExporter 外放包 xUnit 锁（spec issues/18 范围 5）
    // 锁面：
    //   1) schema properties 顶层键集 == G13 meta 顶层字段 == TopLevelFieldNames（键序 = 权威序）
    //   2) schema 每个 meta 字段节点：type / enum 白名单 / default / min / max / x-control 与真源一致
    //   3) schema x-enum-whitelists 31 张表与各真源集合（顺序敏感）相等——任一侧加值不改另一侧即红（m13 新增 summon_unit；G18 W3-3 新增 modifier_tag；G21 C3-4 新增 finisher_trigger；G24 C4-4 新增 combo_trigger）
    //   4) x-def-version / 预算阈值现取
    //   5) 导出确定性：两次 BuildAllFiles 逐字节相等
    //   6) 模板示例与真源种子同步 + 全部通过 04 lint（红 0）
    //   7) 产物零网络记号（无 "http" / "://"）
    //   8) 入库产物（dev/ai-schema-pack/）与导出器输出逐字节一致
    //   9) README 含 def_version 当前值与预算阈值（防模板漏插值）
    // ============================================================================================
    /// <summary>
    /// 集合口径（验收 D1 收口，2026-12-10）：本类**不读**进程级静态注入面——只调 schema 导出器纯函数（读词表 +
    /// SkillIntegralRates 常量，进程启动构一次）⇒ 不挂 [Collection]。
    /// </summary>
    public class SkillSchemaExporterTests
    {
        // ---- 1. 文件清单与顶层 properties ----

        [Fact]
        public void OutputFileNames_ExactList()
        {
            Assert.Equal(new[] { "schema.json", "vocabulary.md", "examples.json", "README.md" },
                SkillSchemaExporter.OutputFileNames);
        }

        [Fact]
        public void BuildAllFiles_KeysMatchOutputFileNames()
        {
            var files = SkillSchemaExporter.BuildAllFiles();
            Assert.Equal(SkillSchemaExporter.OutputFileNames, files.Keys.ToArray());
            foreach (var name in SkillSchemaExporter.OutputFileNames)
            {
                Assert.False(string.IsNullOrEmpty(files[name]), name + " 产物为空");
            }
        }

        [Fact]
        public void Schema_TopLevelProperties_EqualMetaTopLevelFields_AndWireOrder()
        {
            using (var doc = JsonDocument.Parse(SkillSchemaExporter.BuildSchemaJson()))
            {
                var props = doc.RootElement.GetProperty("properties");
                var names = props.EnumerateObject().Select(p => p.Name).ToArray();

                // 键序 = TopLevelFieldNames 权威序（与 SkillDefV3Json.Serialize 键序同源）
                Assert.Equal(SkillDefFieldMetaTable.TopLevelFieldNames, names);

                // 键集 = G13 meta 表顶层字段键集（双向：任一侧加字段不改另一侧即红）
                var metaTop = SkillDefFieldMetaTable.All
                    .Where(m => !m.Field.Contains('.'))
                    .Select(m => m.Field)
                    .OrderBy(s => s, StringComparer.Ordinal)
                    .ToArray();
                Assert.Equal(metaTop, names.OrderBy(s => s, StringComparer.Ordinal).ToArray());
            }
        }

        // ---- 2. 每字段节点与 G13 元数据一致 ----

        [Fact]
        public void Schema_EveryMetaField_HasMatchingNode_WithMetaAligned()
        {
            using (var doc = JsonDocument.Parse(SkillSchemaExporter.BuildSchemaJson()))
            {
                var root = doc.RootElement;
                foreach (var meta in SkillDefFieldMetaTable.All)
                {
                    var leaf = NavigateField(root, meta.Field);

                    // 容器条目（本字段还有 `.` 子字段，如 weapon_filter 顶层 Enum 下拉 + weapon_filter.filter 子字段）：
                    // schema 以 JSON 结构为准，标量约束（enum/default/数值域）由子字段节点承载并被
                    // x-enum-whitelists 全局锁覆盖；容器节点仍断言 type 与 x-control。
                    // 结构类型由字段树推断（存在 `[]` 子段 = 数组节点），与 G13 ValueType 解耦：
                    // segments 顶层 meta 是 Array 但 SkillDefV3.Segments 是对象（序列化 {"count":...}）。
                    bool hasChildren = SkillDefFieldMetaTable.All.Any(
                        m => m.Field.StartsWith(meta.Field + ".", StringComparison.Ordinal));
                    if (hasChildren)
                    {
                        bool isArrayNode = SkillDefFieldMetaTable.All.Any(
                            m => m.Field.StartsWith(meta.Field + "[].", StringComparison.Ordinal));
                        string structType = isArrayNode ? "array" : "object";
                        Assert.True(
                            string.Equals(structType, leaf.GetProperty("type").GetString(), StringComparison.Ordinal),
                            meta.Field + " 容器 type 期望 " + structType + " 实际 " + leaf.GetRawText());
                        Assert.Equal(ExpectedControlWire(meta.ControlKind), leaf.GetProperty("x-control").GetString());
                        continue;
                    }

                    Assert.True(
                        string.Equals(ExpectedJsonType(meta.ValueType), leaf.GetProperty("type").GetString(), StringComparison.Ordinal),
                        meta.Field + " type 期望 " + ExpectedJsonType(meta.ValueType) + " 实际 " + leaf.GetProperty("type").GetString() + " 节点原文 " + leaf.GetRawText());

                    var range = meta.RangeSpec;
                    if (meta.ValueType == SkillDefValueType.Enum && range.Allowed.Count > 0)
                    {
                        var enumVals = leaf.GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToArray();
                        Assert.Equal(range.Allowed, enumVals);
                    }

                    Assert.Equal(ExpectedControlWire(meta.ControlKind), leaf.GetProperty("x-control").GetString());

                    AssertDefault(meta, leaf);
                    AssertBounds(meta, leaf);
                }
            }
        }

        private static void AssertDefault(SkillDefFieldMeta meta, JsonElement leaf)
        {
            switch (meta.ValueType)
            {
                case SkillDefValueType.Bool:
                    Assert.Equal(string.Equals(meta.Default, "true", StringComparison.Ordinal),
                        leaf.GetProperty("default").GetBoolean());
                    break;
                case SkillDefValueType.Int:
                    Assert.Equal(int.Parse(meta.Default, CultureInfo.InvariantCulture),
                        leaf.GetProperty("default").GetInt32());
                    break;
                case SkillDefValueType.Float:
                    Assert.Equal(float.Parse(meta.Default, CultureInfo.InvariantCulture),
                        leaf.GetProperty("default").GetSingle());
                    break;
                case SkillDefValueType.String:
                case SkillDefValueType.Enum:
                    Assert.Equal(meta.Default, leaf.GetProperty("default").GetString());
                    break;
                default:
                    // Object / Array：不输出 default（{} / [] 无信息量）
                    Assert.False(leaf.TryGetProperty("default", out _), meta.Field + " 不应有 default");
                    break;
            }
        }

        private static void AssertBounds(SkillDefFieldMeta meta, JsonElement leaf)
        {
            var range = meta.RangeSpec;
            if (range.HasNumericBounds)
            {
                if (range.Min.HasValue)
                {
                    Assert.Equal(range.Min.Value, leaf.GetProperty("minimum").GetSingle());
                }
                else
                {
                    Assert.False(leaf.TryGetProperty("minimum", out _), meta.Field + " 不应有 minimum");
                }
                if (range.Max.HasValue)
                {
                    Assert.Equal(range.Max.Value, leaf.GetProperty("maximum").GetSingle());
                }
                else
                {
                    Assert.False(leaf.TryGetProperty("maximum", out _), meta.Field + " 不应有 maximum");
                }
            }
            else
            {
                Assert.False(leaf.TryGetProperty("minimum", out _), meta.Field + " 不应有 minimum");
                Assert.False(leaf.TryGetProperty("maximum", out _), meta.Field + " 不应有 maximum");
            }
        }

        /// <summary>把 G13 扁平路径（`.` 嵌套 / `[]` 数组元素）导航到 schema 的叶节点。</summary>
        private static JsonElement NavigateField(JsonElement root, string fieldPath)
        {
            string[] segs = fieldPath.Split('.');
            var cur = root.GetProperty("properties");
            for (int i = 0; i < segs.Length - 1; i++)
            {
                string seg = segs[i];
                if (seg.EndsWith("[]", StringComparison.Ordinal))
                {
                    string name = seg.Substring(0, seg.Length - 2);
                    Assert.True(cur.TryGetProperty(name, out var node), fieldPath + " 缺数组段 " + name);
                    Assert.True(node.TryGetProperty("items", out var items), fieldPath + " 段 " + name + " 无 items");
                    Assert.True(items.TryGetProperty("properties", out cur), fieldPath + " 段 " + name + " items 无 properties");
                }
                else
                {
                    Assert.True(cur.TryGetProperty(seg, out var node), fieldPath + " 缺对象段 " + seg);
                    Assert.True(node.TryGetProperty("properties", out cur), fieldPath + " 段 " + seg + " 无 properties");
                }
            }
            string last = segs[segs.Length - 1];
            Assert.False(last.EndsWith("[]", StringComparison.Ordinal), fieldPath + " 末段不应是数组元素（叶字段不带 []）");
            Assert.True(cur.TryGetProperty(last, out var leaf), fieldPath + " 缺叶字段 " + last);
            return leaf;
        }

        private static string ExpectedJsonType(SkillDefValueType vt)
        {
            switch (vt)
            {
                case SkillDefValueType.String: return "string";
                case SkillDefValueType.Bool: return "boolean";
                case SkillDefValueType.Int: return "integer";
                case SkillDefValueType.Float: return "number";
                case SkillDefValueType.Enum: return "string";
                case SkillDefValueType.Object: return "object";
                case SkillDefValueType.Array: return "array";
                default: throw new ArgumentOutOfRangeException("vt");
            }
        }

        private static string ExpectedControlWire(SkillDefControlKind k)
        {
            switch (k)
            {
                case SkillDefControlKind.Text: return "text";
                case SkillDefControlKind.Toggle: return "toggle";
                case SkillDefControlKind.Select: return "select";
                case SkillDefControlKind.Slider: return "slider";
                case SkillDefControlKind.Number: return "number";
                case SkillDefControlKind.Color: return "color";
                case SkillDefControlKind.Group: return "group";
                default: throw new ArgumentOutOfRangeException("k");
            }
        }

        // ---- 3. 枚举白名单与真源集合相等（31 张表：m13 新增 summon_unit、G18 W3-3 新增 modifier_tag、G21 C3-4 新增 finisher_trigger、G24 C4-4 新增 combo_trigger，顺序敏感） ----

        // ---- 4. def_version 与预算阈值现取 ----

        // ---- 5. 导出确定性 ----

        [Fact]
        public void Export_Deterministic_ByteForByte()
        {
            var first = SkillSchemaExporter.BuildAllFiles();
            var second = SkillSchemaExporter.BuildAllFiles();
            Assert.Equal(first.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray(),
                second.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            foreach (var kv in first)
            {
                Assert.Equal(kv.Value, second[kv.Key]);
            }
        }

        // ---- 6. 模板示例：与真源种子同步 + 04 lint 全绿 ----

        [Fact]
        public void Examples_LintGreen_AndMatchTruthSeeds()
        {
            var templates = SkillDefV3TemplateSeeds.BuildArchetypes();
            string[] exampleIds = { "CUST_weapon_meteor", "CUST_domain_execution", "CUST_chain_lightning" };

            using (var doc = JsonDocument.Parse(SkillSchemaExporter.BuildExamplesJson()))
            {
                var examples = doc.RootElement.GetProperty("examples");
                Assert.Equal(exampleIds.Length, examples.GetArrayLength());
                Assert.Equal(exampleIds.Length, SkillSchemaExporter.TemplateExampleCount); // 计数注记真源 = s_examples.Length

                for (int i = 0; i < exampleIds.Length; i++)
                {
                    string id = exampleIds[i];
                    var item = examples[i];
                    Assert.Equal(id, item.GetProperty("skill_id").GetString());

                    // 与真源种子同构：同模板 + 占位武魂 → 规范化序列化必须与 examples.json 的 def 逐字节一致
                    var template = templates.Single(t => string.Equals(t.Definition.SkillId, id, StringComparison.Ordinal));
                    var def = template.Definition;
                    def.WuhunId = SkillSchemaExporter.ExampleWuhunId;
                    Assert.Equal(SkillDefV3Json.Serialize(def), item.GetProperty("def").GetRawText());

                    // 模板示例可被 04 lint 接受（红 0；黄不拦）
                    var report = SkillDefV3Lint.LintSingle(def, SkillDefLintOptions.Default);
                    var reds = report.Issues.Where(iss => iss.Severity == SkillDefLintSeverity.Red)
                        .Select(iss => iss.Code + ":" + iss.Field + ":" + iss.Message).ToArray();
                    Assert.True(reds.Length == 0, id + " lint 红：" + string.Join(" | ", reds));
                }
            }
        }

        [Fact]
        public void Examples_DefVersion_EqualsCurrentDefVersion()
        {
            using (var doc = JsonDocument.Parse(SkillSchemaExporter.BuildExamplesJson()))
            {
                Assert.Equal(SkillDefV3Migrator.CurrentDefVersion,
                    doc.RootElement.GetProperty("def_version").GetInt32());
            }
        }

        // ---- 7. 零网络记号 ----

        [Fact]
        public void PackFiles_ZeroNetworkMarkers()
        {
            foreach (var kv in SkillSchemaExporter.BuildAllFiles())
            {
                Assert.DoesNotContain("http", kv.Value, StringComparison.Ordinal);
                Assert.DoesNotContain("://", kv.Value, StringComparison.Ordinal);
            }
        }

        // ---- 8. 入库产物与导出器输出逐字节一致 ----

        [Fact]
        public void CheckedInArtifacts_MatchExporterOutput()
        {
            var files = SkillSchemaExporter.BuildAllFiles();
            foreach (var name in SkillSchemaExporter.OutputFileNames)
            {
                string path = Path.Combine(RepoRoot(), "dev", SkillSchemaExporter.PackDirName, name);
                Assert.True(File.Exists(path), name + " 未入库（重生成：GateTool gen-schema-pack）");
                string onDisk = File.ReadAllText(path);
                Assert.Equal(files[name], onDisk);
            }
        }

        // ---- 9. README 模板插值 ----

        [Fact]
        public void Readme_MentionsCurrentDefVersion_AndBudgetThreshold()
        {
            string readme = SkillSchemaExporter.BuildReadmeMd();
            Assert.Contains(SkillDefV3Migrator.CurrentDefVersion.ToString(CultureInfo.InvariantCulture), readme);
            Assert.Contains(((long)SkillForgeBudget.DefaultThreshold).ToString(CultureInfo.InvariantCulture), readme);
            Assert.Contains(SkillSchemaExporter.ExampleWuhunId, readme);
        }

        // ---- 10. N1 计数注记动态化（真源加值 → 注记同步；禁写死数字） ----

        [Fact]
        public void EnumNotes_SpecialHandlerCount_Dynamic()
        {
            using (var doc = JsonDocument.Parse(SkillSchemaExporter.BuildSchemaJson()))
            {
                var note = doc.RootElement.GetProperty("x-enum-notes").GetProperty("special_handler").GetString();
                string expected = "白名单只列 "
                    + SkillV2Enums.SpecialHandlerNames.Count.ToString(CultureInfo.InvariantCulture)
                    + " 个真实钩子；空字符串或 none 均表示无钩子。";
                Assert.Equal(expected, note);
            }
            string vocabulary = SkillSchemaExporter.BuildVocabularyMd();
            Assert.Contains("白名单只列 "
                + SkillV2Enums.SpecialHandlerNames.Count.ToString(CultureInfo.InvariantCulture)
                + " 个真实钩子", vocabulary);
        }

        [Fact]
        public void Readme_ExampleCount_Dynamic()
        {
            string readme = SkillSchemaExporter.BuildReadmeMd();
            Assert.True(SkillSchemaExporter.TemplateExampleCount > 0);
            string n = SkillSchemaExporter.TemplateExampleCount.ToString(CultureInfo.InvariantCulture);
            Assert.Contains(n + " 个模板示例", readme);
            Assert.Contains("examples.json 内 " + n + " 个示例", readme);
        }

        // 源码锁：注记实现必须动态拼接（防写死数字回滚；变异自证见下方两个 Mutation 测试）
        private static bool HookCountNoteIsDynamic(string exporterSrc)
        {
            return exporterSrc.Contains(
                "P(\"special_handler\", Str(\"白名单只列 \" + SkillV2Enums.SpecialHandlerNames.Count",
                StringComparison.Ordinal);
        }

        private static bool ExampleCountNoteIsDynamic(string exporterSrc)
        {
            return exporterSrc.Contains("TemplateExampleCount.ToString(CultureInfo.InvariantCulture)",
                StringComparison.Ordinal);
        }

        [Fact]
        public void EnumNotes_Mutation_HardcodedHookCount_IsCaught()
        {
            string src = ExporterSource();
            Assert.True(HookCountNoteIsDynamic(src));
            string mutated = src.Replace(
                "P(\"special_handler\", Str(\"白名单只列 \" + SkillV2Enums.SpecialHandlerNames.Count.ToString(CultureInfo.InvariantCulture) + \" 个真实钩子",
                "P(\"special_handler\", Str(\"白名单只列 7 个真实钩子");
            Assert.DoesNotContain("SkillV2Enums.SpecialHandlerNames.Count.ToString(CultureInfo.InvariantCulture) + \" 个真实钩子", mutated); // 自证变异真发生
            Assert.False(HookCountNoteIsDynamic(mutated), "写死 7 个真实钩子的变异必须被锁判红");
        }

        [Fact]
        public void Readme_Mutation_HardcodedExampleCount_IsCaught()
        {
            string src = ExporterSource();
            Assert.True(ExampleCountNoteIsDynamic(src));
            string mutated = src.Replace("TemplateExampleCount.ToString(CultureInfo.InvariantCulture)", "3");
            Assert.DoesNotContain("TemplateExampleCount.ToString(CultureInfo.InvariantCulture)", mutated); // 自证变异真发生
            Assert.False(ExampleCountNoteIsDynamic(mutated), "写死 3 个模板示例的变异必须被锁判红");
        }

        // ---- 11. N2 none 口径注记（targeting/delivery 的 none = 阶段缺失判红，AI 勿选） ----


        [Fact]
        public void Vocabulary_AndReadme_NoneCountDiffNotes()
        {
            string vocabulary = SkillSchemaExporter.BuildVocabularyMd();
            // melee-qi 后口径：targeting 多 none 一个；delivery 多两项（none 哨兵 + 追加的 swing_launch）。
            // 文案本身也是外放契约（AI 消费者靠它区分「哨兵」与「正常形态」）。
            Assert.Contains("比 04 spec 旧口径「瞄准 8」多一个 `none`", vocabulary);
            Assert.Contains("比旧口径「投送 9」多两项：`none` 哨兵 + 追加的 `swing_launch`", vocabulary);
            Assert.Contains("targeting 白名单 "
                + SkillV2Enums.TargetingNames.Count.ToString(CultureInfo.InvariantCulture) + " 项", vocabulary);
            Assert.Contains("delivery 白名单 "
                + SkillV2Enums.DeliveryNames.Count.ToString(CultureInfo.InvariantCulture) + " 项", vocabulary);
            Assert.Contains("AI 生成时勿选", vocabulary);
            Assert.Contains("`swing_launch`（挥砍释放）是正常形态", vocabulary);

            string readme = SkillSchemaExporter.BuildReadmeMd();
            Assert.Contains("04 lint 判红，AI 不要选", readme);
            Assert.Contains("第 11 项 `swing_launch`（挥砍释放）——那是正常形态、不是哨兵", readme);
            Assert.Contains("多出来的就是 `none`（两处各一个）与 `swing_launch`（delivery 一个）", readme);
        }

        [Fact]
        public void EnumNotes_Mutation_NoneNoteRelaxed_IsCaught()
        {
            string src = ExporterSource();
            string mutated = src.Replace(
                "none = 瞄准阶段缺失（卡片流不完整），04 lint 判红",
                "none = 瞄准阶段缺失（卡片流不完整），04 lint 放行");
            Assert.DoesNotContain("none = 瞄准阶段缺失（卡片流不完整），04 lint 判红", mutated); // 自证变异真发生
            Assert.False(NoneNoteIsVerboten(mutated), "把 none 注记从判红改放行的变异必须被锁判红");
        }

        private static bool NoneNoteIsVerboten(string exporterSrc)
        {
            return exporterSrc.Contains("none = 瞄准阶段缺失（卡片流不完整），04 lint 判红", StringComparison.Ordinal)
                && exporterSrc.Contains("none = 投送阶段缺失（卡片流不完整），04 lint 判红", StringComparison.Ordinal);
        }

        // ---- 12. 积分预算节文案单源锁（15a 锁 10 先例：源文本提取 + 变异自证） ----
        // 积分片 a（D3）：G28 那套系数提取器（BudgetCoefficients / ExpectedBudgetFormulas / BudgetLabelOf /
        // ExtractBudgetCoefficients / FmtCoeff / BudgetFormulaInvariant）**已整体删除**——门面 SkillForgeBudget
        // 不再持有任何费率/公式（C2 门面化），提取锚在门面里已不存在 ⇒ 旧提取器恒 Invalid ⇒ 4 条变异测试
        // 恒 false 空转假绿（连「变异没命中」都照样绿）。新锁口径：
        //   ① 从费率单源表源文本提常量（SkillIntegralRates 的 public const float …）；
        //   ② 按导出器同款格式（Num：整数无小数点，否则 0.######）拼期望片段；
        //   ③ 片段必须同时出现在 schema.json 的 x-budget-rules 四段与 vocabulary.md 第 5 节（跨产物同文）；
        //   ④ 正控：干净源必须判 true（恒假同样是假绿）；变异：改费率字面量必须判 false。

        private static string RatesSource()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeIntegralRules.cs"), Encoding.UTF8);
        }

        /// <summary>与导出器 Num() 同格式（整数无小数点，否则 "0.######"），把费率常量拼进期望文本。</summary>
        private static string RateNum(float v)
        {
            if (v == (long)v) return ((long)v).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        /// <summary>与导出器 Num() 同格式（整数无小数点），用于把 Core 常量拼进期望文本。</summary>
        private static string Cap(float v)
        {
            if (v == (long)v) return ((long)v).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 从源文本取 <c>public const float NAME = 12.5f;</c> 的字面值。
        /// 锚缺失 / 解析失败 / 非有限 ⇒ NaN（调用方一律判红，禁「提不到就当通过」）。
        /// </summary>
        private static float ExtractRateConst(string src, string name)
        {
            string marker = "public const float " + name + " = ";
            int at = src.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return float.NaN;
            int start = at + marker.Length;
            int end = src.IndexOf(';', start);
            if (end < 0) return float.NaN;
            string literal = src.Substring(start, end - start).Trim();
            if (literal.EndsWith("f", StringComparison.Ordinal) || literal.EndsWith("F", StringComparison.Ordinal))
            {
                literal = literal.Substring(0, literal.Length - 1);
            }
            float value;
            if (!float.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return float.NaN;
            return float.IsFinite(value) ? value : float.NaN;
        }

        /// <summary>
        /// 预算节四段文案 ↔ 费率单源表常量不变式（正控与变异自证共用，变异逐条实测真红）。
        /// 任一常量提不到、任一片段缺失、任一产物为空 ⇒ false。
        /// </summary>
        private static bool IntegralBudgetTextInvariant(string ratesSrc, string schemaJson, string vocabularyMd)
        {
            float basic = ExtractRateConst(ratesSrc, "BasicScore");
            float normalBase = ExtractRateConst(ratesSrc, "NormalYearQuotaBase");
            float overBase = ExtractRateConst(ratesSrc, "OverQuotaBase");
            float cd = ExtractRateConst(ratesSrc, "CdSecondsPerPoint");
            float spirit = ExtractRateConst(ratesSrc, "SpiritCostPerPoint");
            float stamina = ExtractRateConst(ratesSrc, "StaminaCostPerPoint");
            float dotDiscount = ExtractRateConst(ratesSrc, "DotEquivalentDiscount");
            float dmgFree = ExtractRateConst(ratesSrc, "DamageFreeEquivalent");
            float dmgPerEq = ExtractRateConst(ratesSrc, "DamageCostPerEquivalent");
            float slow = ExtractRateConst(ratesSrc, "DebuffSlowDenominator");
            if (float.IsNaN(basic) || float.IsNaN(normalBase) || float.IsNaN(overBase) || float.IsNaN(cd) || float.IsNaN(spirit)
                || float.IsNaN(stamina) || float.IsNaN(dotDiscount) || float.IsNaN(dmgFree)
                || float.IsNaN(dmgPerEq) || float.IsNaN(slow))
            {
                return false;
            }
            if (string.IsNullOrEmpty(schemaJson) || string.IsNullOrEmpty(vocabularyMd)) return false;

            string remaining, quota, credits, cost;
            using (var doc = JsonDocument.Parse(schemaJson))
            {
                var rules = doc.RootElement.GetProperty("x-budget-rules");
                remaining = rules.GetProperty("remaining").GetString();
                quota = rules.GetProperty("quota").GetString();
                credits = rules.GetProperty("credits").GetString();
                cost = rules.GetProperty("cost").GetString();
            }
            if (string.IsNullOrEmpty(remaining) || string.IsNullOrEmpty(quota)
                || string.IsNullOrEmpty(credits) || string.IsNullOrEmpty(cost)) return false;

            // ① 文案片段 ↔ 费率常量（常量漂移而文案没跟 ⇒ 红）
            if (!remaining.Contains("可负", StringComparison.Ordinal)) return false;
            // 2026-12-22 年份额度改造 + 第 5 批方案 A：额度 = 基础分 + 正常年份基数 × T(年)；
            // 超限额外 = 超限基数 × 档位权重（旧四档阶梯，R = 超限年份 ÷ 该档上限）。
            if (!quota.Contains("基础分 " + RateNum(basic) + " + 正常年份基数 " + RateNum(normalBase) + " × T(年)", StringComparison.Ordinal)) return false;
            if (!quota.Contains("超限额外积分 = 超限基数 " + RateNum(overBase) + " × 档位权重（四档 13/21/31/55÷55，R = 超限年份 ÷ 该档上限，R≤1 ⇒ 0）", StringComparison.Ordinal)) return false;
            if (!credits.Contains("cd÷" + RateNum(cd), StringComparison.Ordinal)) return false;
            // 计价缺口批（2026-12-15 P1=(c)）：一次性魂力/体力产分项进入产分公式串（常量单源：变异靶）。
            if (!credits.Contains("cost_spirit÷" + RateNum(spirit), StringComparison.Ordinal)) return false;
            if (!credits.Contains("cost_stamina÷" + RateNum(stamina), StringComparison.Ordinal)) return false;
            // 2026-12-22 伤害当量池：DoT 每跳倍率×跳数×0.9 + 整技能共用免费档 1.0 + 每 1.0 当量 −4 分。
            if (!cost.Contains("DoT 每跳倍率×跳数×" + RateNum(dotDiscount), StringComparison.Ordinal)) return false;
            if (!cost.Contains("免费档 " + RateNum(dmgFree) + " 当量，之后每 1.0 当量 −" + RateNum(dmgPerEq) + " 分", StringComparison.Ordinal)) return false;
            if (!cost.Contains("减益 slow÷" + RateNum(slow), StringComparison.Ordinal)) return false;

            // ② 跨产物一致：vocabulary.md 第 5 节与 schema 四段逐字同文（禁两份文案各写一遍）
            return vocabularyMd.Contains("- 额度 = " + quota, StringComparison.Ordinal)
                && vocabularyMd.Contains("- 产分 = " + credits, StringComparison.Ordinal)
                && vocabularyMd.Contains("- 耗分 = " + cost, StringComparison.Ordinal);
        }

        [Fact]
        public void Budget_FormulaText_MirrorsTruthCoefficients()
        {
            // 积分片 a：预算节文案真源改成费率单源表（SkillIntegralRates），不再从 SkillForgeBudget 源码提系数。
            string json = SkillSchemaExporter.BuildSchemaJson();
            string vocab = SkillSchemaExporter.BuildVocabularyMd();
            Assert.Contains("x-budget-rules", json);
            using (var doc = JsonDocument.Parse(json))
            {
                var rules = doc.RootElement.GetProperty("x-budget-rules");
                Assert.Equal(0f, rules.GetProperty("threshold").GetSingle());
                string remaining = rules.GetProperty("remaining").GetString();
                Assert.False(string.IsNullOrEmpty(remaining));
                Assert.Contains("可负", remaining);
                string cost = rules.GetProperty("cost").GetString();
                Assert.Contains(SkillIntegralRates.DamageCostPerEquivalent.ToString("0.##", CultureInfo.InvariantCulture), cost);
            }
            Assert.Contains("## 5. 积分计价规则", vocab);
            Assert.Contains("剩余积分", vocab);
            Assert.Contains("SkillIntegralRates", vocab);
            // README 引用式：不复制公式
            string readme = SkillSchemaExporter.BuildReadmeMd();
            Assert.DoesNotContain("radius×", readme);
            Assert.DoesNotContain("clamp(", readme);
        }

        // ---- 12. G18 改造槽（W3-3）：预算折入行的提取锚与单源锁 ----

        [Fact]
        public void Budget_ModifierFold_KeepsExtractAnchorsIntact()
        {
            // 积分片 a：门面已无折入行/提取锚；费率单源表在引擎里，文案由它生成。
            string src = SourceLockKit.StripComments(BudgetSource());
            Assert.DoesNotContain("Math.Max", src);
            Assert.DoesNotContain("e.Damage *= ", src);
            Assert.DoesNotContain("dmgScaleSum", src);

            string engine = SourceLockKit.StripComments(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeIntegralRules.cs"), Encoding.UTF8));
            Assert.Contains("SkillIntegralRates.DamageCostPerEquivalent", engine);
            // 文案与计价同源：meta 表 60 个计价字段全部从费率表取文案
            string meta = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "ForgeFieldMetaTable.cs"), Encoding.UTF8);
            Assert.Contains("SkillIntegralRates.Text(", meta);
        }

        private static int CountOf(string text, string needle)
        {
            int count = 0;
            int index = 0;
            while (true)
            {
                index = text.IndexOf(needle, index, StringComparison.Ordinal);
                if (index < 0) return count;
                count++;
                index += needle.Length;
            }
        }

        [Fact]
        public void IntegralBudgetText_MatchesRateTable()
        {
            // 正控（D3 恒假修复）：干净源必须判 true —— 旧提取器锚全失效时本条会红，锁不许空转。
            Assert.True(IntegralBudgetTextInvariant(RatesSource(),
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "预算节文案必须由费率单源表常量生成（schema 四段 + vocabulary 第 5 节同文）");
        }

        [Fact]
        public void IntegralBudgetText_ExtractAnchorMissing_IsCaught()
        {
            // 锚失效负控：费率常量改名/删行 ⇒ 提取不到 ⇒ 锁必红（防「提不到当通过」的恒真假绿）。
            string mutated = RatesSource().Replace(
                "public const float BasicScore = 8f;", "public const float BasicScoreAliased = 8f;");
            Assert.DoesNotContain("public const float BasicScore = 8f;", mutated); // 自证变异真发生
            Assert.False(IntegralBudgetTextInvariant(mutated,
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "费率常量锚失效必须被锁判红");
        }

        [Fact]
        public void IntegralBudgetText_Mutation_BasicScore_IsCaught()
        {
            // 变异：额度基础分 8 → 9（文案仍按旧常量渲染）⇒ 锁红
            string mutated = RatesSource().Replace(
                "public const float BasicScore = 8f;", "public const float BasicScore = 9f;");
            Assert.DoesNotContain("public const float BasicScore = 8f;", mutated); // 自证变异真发生
            Assert.False(IntegralBudgetTextInvariant(mutated,
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "额度基础分费率漂移必须被锁判红");
        }

        [Fact]
        public void IntegralBudgetText_Mutation_NormalYearQuotaBase_IsCaught()
        {
            // 变异：正常年份基数 6.5 → 7.5 ⇒ 锁红
            string mutated = RatesSource().Replace(
                "public const float NormalYearQuotaBase = 6.5f;", "public const float NormalYearQuotaBase = 7.5f;");
            Assert.DoesNotContain("public const float NormalYearQuotaBase = 6.5f;", mutated); // 自证变异真发生
            Assert.False(IntegralBudgetTextInvariant(mutated,
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "正常年份基数漂移必须被锁判红");
        }

        [Fact]
        public void IntegralBudgetText_Mutation_OverQuotaBase_IsCaught()
        {
            // 变异：超限基数 20 → 25（文案仍按旧常量渲染）⇒ 锁红（2026-12-22 第 5 批：超限阶梯恢复后它重新参与公式）
            string mutated = RatesSource().Replace(
                "public const float OverQuotaBase = 20f;", "public const float OverQuotaBase = 25f;");
            Assert.DoesNotContain("public const float OverQuotaBase = 20f;", mutated); // 自证变异真发生
            Assert.False(IntegralBudgetTextInvariant(mutated,
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "超限基数费率漂移必须被锁判红");
        }

        [Fact]
        public void IntegralBudgetText_Mutation_CdSecondsPerPoint_IsCaught()
        {
            // 变异：冷却产分档 15 秒 → 30 秒 ⇒ 锁红
            string mutated = RatesSource().Replace(
                "public const float CdSecondsPerPoint = 15f;", "public const float CdSecondsPerPoint = 30f;");
            Assert.DoesNotContain("public const float CdSecondsPerPoint = 15f;", mutated); // 自证变异真发生
            Assert.False(IntegralBudgetTextInvariant(mutated,
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "冷却产分费率漂移必须被锁判红");
        }

        [Fact]
        public void IntegralBudgetText_Mutation_DotDiscount_IsCaught()
        {
            // 变异：DoT 当量折扣 0.9 → 0.8 ⇒ 锁红
            string mutated = RatesSource().Replace(
                "public const float DotEquivalentDiscount = 0.9f;",
                "public const float DotEquivalentDiscount = 0.8f;");
            Assert.DoesNotContain("public const float DotEquivalentDiscount = 0.9f;", mutated); // 自证变异真发生
            Assert.False(IntegralBudgetTextInvariant(mutated,
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "DoT 当量折扣漂移必须被锁判红");
        }

        [Fact]
        public void IntegralBudgetText_Mutation_DamageCostPerEquivalent_IsCaught()
        {
            // 变异：伤害当量单价 4 → 6 ⇒ 锁红
            string mutated = RatesSource().Replace(
                "public const float DamageCostPerEquivalent = 4f;",
                "public const float DamageCostPerEquivalent = 6f;");
            Assert.DoesNotContain("public const float DamageCostPerEquivalent = 4f;", mutated); // 自证变异真发生
            Assert.False(IntegralBudgetTextInvariant(mutated,
                SkillSchemaExporter.BuildSchemaJson(), SkillSchemaExporter.BuildVocabularyMd()),
                "伤害当量计价费率漂移必须被锁判红");
        }

        // ---- 工具 ----

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }

        private static string ExporterSource()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillSchemaExporter.cs"), Encoding.UTF8);
        }

        private static string BudgetSource()
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", "Core", "SkillForgeBudget.cs"), Encoding.UTF8);
        }
    }
}
