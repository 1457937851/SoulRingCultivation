using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Xunit;

namespace DouluoDalu.Tests
{
    // ============================================================================================
    // 工坊参数元数据外放产物 xUnit 锁（规格 spec-forge-ui-w1-meta-2026-12-09.md §6）
    // 锁面：
    //   1) 入库产物（dev/ai-schema-pack/forge-schema.json）与导出器输出逐字节一致
    //      （缺文件红；消息带重生成命令；写盘唯一入口 = GateTool gen-forge-schema）
    //   2) 导出确定性：连调两次逐字节相等
    //   3) 结构锁：单行压缩 / field_count == All.Count / layers 序 == 层声明序 /
    //      每字段节点与表条目逐项对齐（field/label/control/default/min/max/unit/visible_when/
    //      score_rule/enum_values/catalog_ref/notes）
    //   4) 零网络记号：产物禁 "http" / "://"
    //   5) 片 2 三节结构锁：根级 stat_vocabulary(56) / shape_catalog(128=6+44+78) /
    //      target_delivery_matrix(targets 7 / deliveries 4 / blocked 6) 与 Core 三表逐字对齐，
    //      含节点键集与根级键序锁（字节漂移锁由第 1 项自动覆盖）
    //
    // 本类只读（不写盘），不挂 [Collection]（与范本 SkillSchemaExporterTests 同：只读 ⇒ 无并行竞态）。
    // ============================================================================================
    public class ForgeSchemaExporterTests
    {
        // ---- 1. 入库产物逐字节 ----

        [Fact]
        public void CheckedInArtifact_MatchExporterOutput()
        {
            string path = Path.Combine(RepoRoot(), "dev", "ai-schema-pack", ForgeSchemaExporter.OutputFileName);
            Assert.True(File.Exists(path),
                ForgeSchemaExporter.OutputRelativePath + " 未入库（重生成：GateTool gen-forge-schema <repoRoot> <coreDll>）");

            string onDisk = File.ReadAllText(path);
            Assert.Equal(ForgeSchemaExporter.BuildForgeSchemaJson(), onDisk);
        }

        // ---- 2. 确定性 ----

        [Fact]
        public void Export_Deterministic_ByteForByte()
        {
            string a = ForgeSchemaExporter.BuildForgeSchemaJson();
            string b = ForgeSchemaExporter.BuildForgeSchemaJson();
            Assert.Equal(a, b, StringComparer.Ordinal);
        }

        // ---- 3. 结构锁 ----

        [Fact]
        public void Export_Structure_MatchesTable()
        {
            string json = ForgeSchemaExporter.BuildForgeSchemaJson();

            // 单行压缩：不含换行（与现役 schema.json 同口径）
            Assert.DoesNotContain("\n", json, StringComparison.Ordinal);
            Assert.DoesNotContain("\r", json, StringComparison.Ordinal);

            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;

                Assert.Equal(ForgeSchemaExporter.GeneratorLabel, root.GetProperty("generator").GetString());
                Assert.Equal(ForgeSchemaExporter.SourceLabel, root.GetProperty("source").GetString());
                Assert.Equal(ForgeFieldMetaTable.All.Count, root.GetProperty("field_count").GetInt32());
                Assert.Equal(ForgeFieldMetaTable.MaxEffectBlocks, root.GetProperty("max_effect_blocks").GetInt32());

                // layers 序 == LayerNames 声明序；层内字段序 == 表声明序
                var layers = root.GetProperty("layers").EnumerateArray().ToArray();
                Assert.Equal(ForgeFieldMetaTable.LayerNames.ToArray(), layers.Select(l => l.GetProperty("layer").GetString()).ToArray());

                int total = 0;
                foreach (var layerNode in layers)
                {
                    string layer = layerNode.GetProperty("layer").GetString();
                    var expectedRows = ForgeFieldMetaTable.ForLayer(layer);
                    var nodeFields = layerNode.GetProperty("fields").EnumerateArray().ToArray();

                    Assert.Equal(expectedRows.Count, nodeFields.Length);
                    for (int i = 0; i < expectedRows.Count; i++)
                    {
                        AssertFieldNode(expectedRows[i], nodeFields[i]);
                    }
                    total += nodeFields.Length;
                }
                Assert.Equal(ForgeFieldMetaTable.All.Count, total);
            }
        }

        // ---- 5. 片 2 三节（stat_vocabulary / shape_catalog / target_delivery_matrix）----

        [Fact]
        public void Export_VocabSections_MatchCoreTables()
        {
            string json = ForgeSchemaExporter.BuildForgeSchemaJson();
            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;

                // 根级键集与键序（现有五键不动，片 2 追加三节；漂移即红）
                var topKeys = root.EnumerateObject().Select(p => p.Name).ToArray();
                Assert.Equal(
                    new[] { "generator", "source", "field_count", "max_effect_blocks", "layers",
                            "stat_vocabulary", "shape_catalog", "target_delivery_matrix",
                            // 被动平衡批 5（spec passive-balance §9）：根级再追加三节，上面八个键序零改动
                            "max_passive_effects", "passive_count_factor", "passive_effects" },
                    topKeys);

                // 1) stat_vocabulary：56 条，与 ForgeStatVocabulary.All 逐字对齐
                var stats = root.GetProperty("stat_vocabulary").EnumerateArray().ToArray();
                Assert.Equal(ForgeStatVocabulary.All.Count, stats.Length);
                Assert.Equal(56, stats.Length);
                for (int i = 0; i < stats.Length; i++)
                {
                    var e = ForgeStatVocabulary.All[i];
                    Assert.Equal(e.Wire, stats[i].GetProperty("wire").GetString());
                    Assert.Equal(e.Label, stats[i].GetProperty("label").GetString());
                    Assert.Equal(e.GroupWire, stats[i].GetProperty("group").GetString());
                    Assert.Equal(e.ActiveExpose, stats[i].GetProperty("active").GetBoolean());
                    Assert.Equal(e.PassiveExpose, stats[i].GetProperty("passive").GetBoolean());
                    Assert.Equal(e.PricingWire, stats[i].GetProperty("pricing").GetString());
                    Assert.Equal(e.Denominator, NullableFloat(stats[i], "denominator"));
                    Assert.Equal(e.Notes, NullableString(stats[i], "notes"));
                    AssertKeys(stats[i], "wire", "label", "group", "active", "passive", "pricing", "denominator", "notes");
                }

                // 2) shape_catalog：128 条（6+44+78），与 ForgeShapeCatalog.All 逐字对齐
                var shapes = root.GetProperty("shape_catalog").EnumerateArray().ToArray();
                Assert.Equal(ForgeShapeCatalog.All.Count, shapes.Length);
                Assert.Equal(128, shapes.Length);
                Assert.Equal(6, shapes.Count(s => s.GetProperty("kind").GetString() == ForgeShapeCatalog.KindCrescent));
                Assert.Equal(44, shapes.Count(s => s.GetProperty("kind").GetString() == ForgeShapeCatalog.KindVanilla));
                Assert.Equal(78, shapes.Count(s => s.GetProperty("kind").GetString() == ForgeShapeCatalog.KindWeapon));
                for (int i = 0; i < shapes.Length; i++)
                {
                    var e = ForgeShapeCatalog.All[i];
                    Assert.Equal(e.Kind, shapes[i].GetProperty("kind").GetString());
                    Assert.Equal(e.Wire, shapes[i].GetProperty("wire").GetString());
                    Assert.Equal(e.Label, shapes[i].GetProperty("label").GetString());
                    Assert.Equal(e.SourceRef, shapes[i].GetProperty("source_ref").GetString());
                    Assert.Equal(e.OrientationFixDeg, NullableFloat(shapes[i], "orientation_fix_deg"));
                    AssertKeys(shapes[i], "kind", "wire", "label", "source_ref", "orientation_fix_deg");
                }

                // 3) target_delivery_matrix：7 × 4 × 6 禁格，禁因取自单源表
                var matrix = root.GetProperty("target_delivery_matrix");
                AssertKeys(matrix, "targets", "deliveries", "blocked");
                Assert.Equal(ForgeTargetDeliveryMatrix.Targets.ToArray(),
                    matrix.GetProperty("targets").EnumerateArray().Select(v => v.GetString()).ToArray());
                Assert.Equal(ForgeTargetDeliveryMatrix.Deliveries.ToArray(),
                    matrix.GetProperty("deliveries").EnumerateArray().Select(v => v.GetString()).ToArray());

                var blocked = matrix.GetProperty("blocked").EnumerateArray().ToArray();
                Assert.Equal(ForgeTargetDeliveryMatrix.Blocked.Count, blocked.Length);
                Assert.Equal(6, blocked.Length);
                for (int i = 0; i < blocked.Length; i++)
                {
                    var b = ForgeTargetDeliveryMatrix.Blocked[i];
                    Assert.Equal(b.Target, blocked[i].GetProperty("target").GetString());
                    Assert.Equal(b.Delivery, blocked[i].GetProperty("delivery").GetString());
                    Assert.Equal(b.Reason, blocked[i].GetProperty("reason").GetString());
                    AssertKeys(blocked[i], "target", "delivery", "reason");
                }
            }
        }

        // ---- 4. 零网络记号 ----

        [Fact]
        public void Export_ZeroNetworkMarkers()
        {
            string json = ForgeSchemaExporter.BuildForgeSchemaJson();
            Assert.DoesNotContain("http", json, StringComparison.Ordinal);
            Assert.DoesNotContain("://", json, StringComparison.Ordinal);
        }

        // ---- 工具 ----

        private static void AssertFieldNode(ForgeFieldMeta meta, JsonElement node)
        {
            string id = meta.Layer + " / " + meta.Field;

            Assert.Equal(meta.Field, node.GetProperty("field").GetString());
            Assert.Equal(meta.Label, node.GetProperty("label").GetString());
            Assert.Equal(meta.Control.ToString(), node.GetProperty("control").GetString());
            Assert.Equal(meta.Default, NullableString(node, "default"));
            Assert.Equal(meta.Min, NullableFloat(node, "min"));
            Assert.Equal(meta.Max, NullableFloat(node, "max"));
            Assert.Equal(meta.Unit, NullableString(node, "unit"));
            Assert.Equal(meta.VisibleWhen, NullableString(node, "visible_when"));
            Assert.Equal(meta.ScoreRule, NullableString(node, "score_rule"));
            Assert.Equal(meta.CatalogRef, NullableString(node, "catalog_ref"));
            Assert.Equal(meta.Notes, NullableString(node, "notes"));

            var enums = node.GetProperty("enum_values").EnumerateArray().ToArray();
            Assert.Equal(meta.EnumValues.Length, enums.Length);
            for (int i = 0; i < meta.EnumValues.Length; i++)
            {
                Assert.Equal(meta.EnumValues[i].Wire, enums[i].GetProperty("wire").GetString());
                Assert.Equal(meta.EnumValues[i].Label, enums[i].GetProperty("label").GetString());
            }

            // 字段节点键集固定（顺序无关；防悄悄多/少列）
            var expectedKeys = new[]
            {
                "field", "label", "control", "default", "min", "max", "unit",
                "visible_when", "score_rule", "enum_values", "catalog_ref", "notes"
            }.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            var actualKeys = node.EnumerateObject().Select(p => p.Name)
                .OrderBy(k => k, StringComparer.Ordinal).ToArray();
            Assert.True(expectedKeys.SequenceEqual(actualKeys, StringComparer.Ordinal),
                "字段节点键集不符：" + id + "（实际：" + string.Join(",", actualKeys) + "）");
        }

        private static void AssertKeys(JsonElement node, params string[] expected)
        {
            var exp = expected.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            var act = node.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray();
            Assert.True(exp.SequenceEqual(act, StringComparer.Ordinal),
                "节点键集不符（实际：" + string.Join(",", act) + "）");
        }

        private static string NullableString(JsonElement node, string name)
        {
            var p = node.GetProperty(name);
            return p.ValueKind == JsonValueKind.Null ? null : p.GetString();
        }

        private static float? NullableFloat(JsonElement node, string name)
        {
            var p = node.GetProperty(name);
            return p.ValueKind == JsonValueKind.Null ? (float?)null : (float)p.GetDouble();
        }

        private static string RepoRoot([CallerFilePath] string testFile = "")
        {
            string dir = Path.GetDirectoryName(testFile);
            return Path.GetFullPath(Path.Combine(dir ?? ".", ".."));
        }
    }
}
