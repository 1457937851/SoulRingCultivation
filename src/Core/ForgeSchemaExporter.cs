using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeSchemaExporter：魂技工坊五层模型参数元数据的外放文本生成器
    //（纯核心层，零 Unity / 零第三方依赖 / 零 catch）
    // 唯一真源 = ForgeFieldMetaTable（本文件不硬编码任何字段/枚举/值域）。
    //
    // 分层分工照现役 SkillSchemaExporter 范式（不改旧文件、不改其 OutputFileNames 锁）：
    //   1) Core（本文件）现取生成单行压缩 JSON 文本；
    //   2) dev/GateTool gen-forge-schema 是唯一写盘点（dev/ai-schema-pack/forge-schema.json）；
    //   3) dev/gen_forge_docs.py 读该 json 渲染 docs/工坊参数表.md；
    //   4) tests/ForgeSchemaExporterTests.cs 只读逐字节比对（不写盘 ⇒ 无并行竞态）。
    //
    // 铁律：确定性（无时间戳/随机/环境依赖；键序固定）、单行压缩、UTF-8 无 BOM、LF、零网络记号。
    // ============================================================================================

    /// <summary>工坊参数元数据外放 JSON 生成器（纯函数，确定性输出）。</summary>
    public static class ForgeSchemaExporter
    {
        /// <summary>产物文件名（落点 dev/ai-schema-pack/）。</summary>
        public const string OutputFileName = "forge-schema.json";

        /// <summary>产物相对仓库根的路径（文档生成器与 Gate 同源引用）。</summary>
        public const string OutputRelativePath = "dev/ai-schema-pack/forge-schema.json";

        /// <summary>真源标识（写进产物 source 字段，供人读定位）。</summary>
        public const string SourceLabel = "src/Core/ForgeFieldMetaTable.cs";

        /// <summary>生成器标识（写进产物 generator 字段）。</summary>
        public const string GeneratorLabel = "ForgeSchemaExporter";

        /// <summary>构建 forge-schema.json 全文（单行压缩 JSON）。</summary>
        public static string BuildForgeSchemaJson()
        {
            var top = new List<KeyValuePair<string, string>>(8);
            top.Add(P("generator", Str(GeneratorLabel)));
            top.Add(P("source", Str(SourceLabel)));
            top.Add(P("field_count", Int(ForgeFieldMetaTable.All.Count)));
            top.Add(P("max_effect_blocks", Int(ForgeFieldMetaTable.MaxEffectBlocks)));
            top.Add(P("layers", LayersJson()));
            // 片 2（规格 spec-forge-ui-w2-vocab-2026-12-09 §6）：根级追加三节，现有键序零改动。
            top.Add(P("stat_vocabulary", StatVocabularyJson()));
            top.Add(P("shape_catalog", ShapeCatalogJson()));
            top.Add(P("target_delivery_matrix", TargetDeliveryMatrixJson()));
            // 被动平衡批 5（spec passive-balance §9）：根级再追加三节（键数上限 + 键数递减 + 逐键帽/费率），
            // 上面八个键序零改动 ⇒ 键序锁只多尾部三项（ForgeSchemaExporterTests）。
            top.Add(P("max_passive_effects", Int(SkillParamRules.MaxPassiveEffects)));
            top.Add(P("passive_count_factor", PassiveCountFactorJson()));
            top.Add(P("passive_effects", PassiveEffectsJson()));
            return ObjOrdered(top);
        }

        // ============================================================================================
        // 被动三节（批 5；真源 = SkillV2Enums.MaxPassiveEffects / PassiveSlotKeys / PassiveEffectRates）
        // ============================================================================================

        /// <summary>键数递减 f(n)（键序 1..MaxPassiveEffects；值真源 = <see cref="PassiveSlotKeys.CountFactor"/>）。</summary>
        private static string PassiveCountFactorJson()
        {
            var pairs = new List<KeyValuePair<string, string>>(SkillParamRules.MaxPassiveEffects);
            for (int n = 1; n <= SkillParamRules.MaxPassiveEffects; n++)
            {
                pairs.Add(P(n.ToString(CultureInfo.InvariantCulture),
                    Num(PassiveSlotKeys.CountFactor(n))));
            }
            return ObjOrdered(pairs);
        }

        /// <summary>
        /// 逐键帽 + 费率（35 行，声明序 = <see cref="PassiveEffectRates.All"/>）。
        /// 键序：wire,slot,pricing,base_cap,rate,dose_max_builtin,strength_equiv,note。
        /// <para>**实际写侧帽 = base_cap × passive_count_factor[n]**（n = 该被动属性行数）——
        /// 这里只导基础帽，递减系数单列，禁在导出层再乘一次（否则 AI/文档会拿两套帽）。</para>
        /// <para>`attack_pct` 不单列：它与 `damage_pct` 同槽，帽子/费率/别名全部经
        /// <see cref="PassiveSlotKeys"/> 继承（导出只给规范 wire）。</para>
        /// </summary>
        private static string PassiveEffectsJson()
        {
            var all = PassiveEffectRates.All;
            var sb = new StringBuilder(8192);
            sb.Append('[');
            for (int i = 0; i < all.Count; i++)
            {
                if (i > 0) sb.Append(',');
                PassiveEffectRate row = all[i];
                float baseCap;
                if (!PassiveSlotKeys.TryGetDeclaredCapBase(row.Wire, out baseCap))
                {
                    // 费率表建表时就按槽校验过 wire（PassiveEffectRates.E 构造器），走到这里说明两表已分叉
                    throw new InvalidOperationException("费率行不在被动键→槽表里：" + row.Wire);
                }
                var pairs = new List<KeyValuePair<string, string>>(8);
                pairs.Add(P("wire", Str(row.Wire)));
                pairs.Add(P("slot", Str(PassiveSlotKeys.WireName(row.Slot))));
                pairs.Add(P("pricing", Str(PassiveEffectRates.PricingWire(row.Pricing))));
                pairs.Add(P("base_cap", Num(baseCap)));
                pairs.Add(P("rate", Num(PassiveEffectRates.DefaultRate(row.Wire))));
                pairs.Add(P("dose_max_builtin", Num(row.DoseMaxBuiltin)));
                pairs.Add(P("strength_equiv", Num(row.StrengthEquiv)));
                pairs.Add(P("note", Str(row.Note)));
                sb.Append(ObjOrdered(pairs));
            }
            sb.Append(']');
            return sb.ToString();
        }

        // ============================================================================================
        // layers
        // ============================================================================================

        private static string LayersJson()
        {
            var sb = new StringBuilder(16384);
            sb.Append('[');
            bool firstLayer = true;
            foreach (var layer in ForgeFieldMetaTable.LayerNames)
            {
                var rows = ForgeFieldMetaTable.ForLayer(layer);
                if (!firstLayer) sb.Append(',');
                firstLayer = false;

                var layerObj = new List<KeyValuePair<string, string>>(2);
                layerObj.Add(P("layer", Str(layer)));
                layerObj.Add(P("fields", FieldsJson(rows)));
                sb.Append(ObjOrdered(layerObj));
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string FieldsJson(List<ForgeFieldMeta> rows)
        {
            var sb = new StringBuilder(8192);
            sb.Append('[');
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(FieldJson(rows[i]));
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string FieldJson(ForgeFieldMeta meta)
        {
            var pairs = new List<KeyValuePair<string, string>>(12);
            pairs.Add(P("field", Str(meta.Field)));
            pairs.Add(P("label", Str(meta.Label)));
            pairs.Add(P("control", Str(ControlWire(meta.Control))));
            pairs.Add(P("default", meta.Default == null ? "null" : Str(meta.Default)));
            pairs.Add(P("min", meta.Min.HasValue ? Num(meta.Min.Value) : "null"));
            pairs.Add(P("max", meta.Max.HasValue ? Num(meta.Max.Value) : "null"));
            pairs.Add(P("unit", meta.Unit == null ? "null" : Str(meta.Unit)));
            pairs.Add(P("visible_when", meta.VisibleWhen == null ? "null" : Str(meta.VisibleWhen)));
            pairs.Add(P("score_rule", meta.ScoreRule == null ? "null" : Str(meta.ScoreRule)));
            pairs.Add(P("enum_values", EnumValuesJson(meta.EnumValues)));
            pairs.Add(P("catalog_ref", meta.CatalogRef == null ? "null" : Str(meta.CatalogRef)));
            pairs.Add(P("notes", meta.Notes == null ? "null" : Str(meta.Notes)));
            return ObjOrdered(pairs);
        }

        private static string EnumValuesJson(ForgeEnumOption[] options)
        {
            if (options == null || options.Length == 0) return "[]";
            var sb = new StringBuilder(256);
            sb.Append('[');
            for (int i = 0; i < options.Length; i++)
            {
                if (i > 0) sb.Append(',');
                var pairs = new List<KeyValuePair<string, string>>(2);
                pairs.Add(P("wire", Str(options[i].Wire)));
                pairs.Add(P("label", Str(options[i].Label)));
                sb.Append(ObjOrdered(pairs));
            }
            sb.Append(']');
            return sb.ToString();
        }

        // ============================================================================================
        // stat_vocabulary / shape_catalog / target_delivery_matrix（片 2 三节；真源 = Core 三张新表）
        // ============================================================================================

        /// <summary>属性总表（56 条；键序 wire,label,group,active,passive,pricing,denominator,notes）。</summary>
        private static string StatVocabularyJson()
        {
            var all = ForgeStatVocabulary.All;
            var sb = new StringBuilder(8192);
            sb.Append('[');
            for (int i = 0; i < all.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var e = all[i];
                var pairs = new List<KeyValuePair<string, string>>(8);
                pairs.Add(P("wire", Str(e.Wire)));
                pairs.Add(P("label", Str(e.Label)));
                pairs.Add(P("group", Str(e.GroupWire)));
                pairs.Add(P("active", e.ActiveExpose ? "true" : "false"));
                pairs.Add(P("passive", e.PassiveExpose ? "true" : "false"));
                pairs.Add(P("pricing", Str(e.PricingWire)));
                pairs.Add(P("denominator", e.Denominator.HasValue ? Num(e.Denominator.Value) : "null"));
                pairs.Add(P("notes", e.Notes == null ? "null" : Str(e.Notes)));
                sb.Append(ObjOrdered(pairs));
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>造型目录（128 条；键序 kind,wire,label,source_ref,orientation_fix_deg）。</summary>
        private static string ShapeCatalogJson()
        {
            var all = ForgeShapeCatalog.All;
            var sb = new StringBuilder(16384);
            sb.Append('[');
            for (int i = 0; i < all.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var e = all[i];
                var pairs = new List<KeyValuePair<string, string>>(5);
                pairs.Add(P("kind", Str(e.Kind)));
                pairs.Add(P("wire", Str(e.Wire)));
                pairs.Add(P("label", Str(e.Label)));
                pairs.Add(P("source_ref", Str(e.SourceRef)));
                pairs.Add(P("orientation_fix_deg", e.OrientationFixDeg.HasValue ? Num(e.OrientationFixDeg.Value) : "null"));
                sb.Append(ObjOrdered(pairs));
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>目标 × 投送矩阵（targets 7 / deliveries 4 / blocked 6；禁因单源）。</summary>
        private static string TargetDeliveryMatrixJson()
        {
            var targets = new List<KeyValuePair<string, string>>(3);
            targets.Add(P("targets", WireListJson(ForgeTargetDeliveryMatrix.Targets)));
            targets.Add(P("deliveries", WireListJson(ForgeTargetDeliveryMatrix.Deliveries)));

            var blocked = ForgeTargetDeliveryMatrix.Blocked;
            var sb = new StringBuilder(1024);
            sb.Append('[');
            for (int i = 0; i < blocked.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var pairs = new List<KeyValuePair<string, string>>(3);
                pairs.Add(P("target", Str(blocked[i].Target)));
                pairs.Add(P("delivery", Str(blocked[i].Delivery)));
                pairs.Add(P("reason", Str(blocked[i].Reason)));
                sb.Append(ObjOrdered(pairs));
            }
            sb.Append(']');
            targets.Add(P("blocked", sb.ToString()));
            return ObjOrdered(targets);
        }

        private static string WireListJson(IReadOnlyList<string> wires)
        {
            var sb = new StringBuilder(256);
            sb.Append('[');
            for (int i = 0; i < wires.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Str(wires[i]));
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>控件枚举 → 线名（与 C# 枚举名逐字一致，文档/工具两侧共用一份）。</summary>
        private static string ControlWire(ForgeControlKind kind)
        {
            switch (kind)
            {
                case ForgeControlKind.Slider: return "Slider";
                case ForgeControlKind.Select: return "Select";
                case ForgeControlKind.Toggle: return "Toggle";
                case ForgeControlKind.Number: return "Number";
                case ForgeControlKind.Text: return "Text";
                case ForgeControlKind.Composite: return "Composite";
                case ForgeControlKind.Hidden: return "Hidden";
                default: return kind.ToString();
            }
        }

        // ============================================================================================
        // JSON 片段辅助（复用 MiniJson 转义；键序固定的有序对象）
        // ============================================================================================

        private static KeyValuePair<string, string> P(string key, string value)
        {
            return new KeyValuePair<string, string>(key, value);
        }

        /// <summary>有序对象拼接（不排序；确定性靠调用方固定键序）。</summary>
        private static string ObjOrdered(List<KeyValuePair<string, string>> pairs)
        {
            var sb = new StringBuilder(256);
            sb.Append('{');
            for (int i = 0; i < pairs.Count; i++)
            {
                if (i > 0) sb.Append(',');
                MiniJson.Esc(pairs[i].Key, sb);
                sb.Append(':');
                sb.Append(pairs[i].Value);
            }
            sb.Append('}');
            return sb.ToString();
        }

        private static string Str(string s)
        {
            return MiniJson.Str(s ?? "");
        }

        private static string Int(int v)
        {
            return v.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>数值字面量：整值无小数点。</summary>
        private static string Num(float v)
        {
            if (v == (long)v) return ((long)v).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }
    }
}
