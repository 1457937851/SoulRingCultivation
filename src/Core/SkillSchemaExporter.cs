using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DouluoDalu
{
    // ============================================================================================
    // M8-18a SkillSchemaExporter：AI 辅助创作外放包生成器（纯核心层，零 Unity / 零第三方依赖 / 零 catch）
    // 见 .scratch/m8-custom-soul-skill-platform/issues/18-ai-assisted-creation-schema-pack.md
    // 与 spec §6.12（D16，尘 2026-11-27 拍板）。
    //
    // 输入 = 04 单元数据真源（全部现取，本文件零枚举值/字段集硬编码复制）：
    //   SkillDefFieldMetaTable（G13 每字段 type/default/range/control_kind）
    //   SkillDefFieldMetaTable.TopLevelFieldNames（顶层 JSON 键权威顺序）
    //   SkillV2Enums（targeting/delivery/payload/special_handler/passive/projectile_pattern 线名）
    //   SkillDefV3Wire（school/curve/modifier_op/window/repeat/weapon_filter/condition/环境/相位线名）
    //   SkillDamageTypeVocabulary / SkillDebuffVocabulary / SkillBuffVocabulary / SkillResourceKind /
    //   SkillCleanseScope（伤害类型 10 / 减益 6 / buff 维 44 / 资源 / 净化域）
    //   SkillParamRules（target/delivery/payload/condition/effect 参数键白名单）
    //   PayloadRequiredKeys / DeliveryRequiredKeys（per-kind / per-shape 必需键 + 落种值 + 建议）
    //   SkillVanillaProjectileCatalog / SkillVanillaWeaponCatalog（原版投射物 44 / 武器 78 prefab 白名单）
    //   SkillForgeFieldLabels（字段/参数中文标签，编辑器 UI 同源）
    //   SkillForgeBudget.DefaultThreshold（
    //       **身份标记，不是判据**：积分制拍板后阈值概念已退役（H3），Total 可负、警告线恒 0；
    //       本常量只为外放包 x-budget-rules.threshold 保持「键不变 + 值 0」而保留，禁在新代码里当阈值判据用）
    //   SkillDefV3Migrator.CurrentDefVersion（def_version 当前值）
    //   SkillDefV3TemplateSeeds.BuildArchetypes（模板示例：原型模式种子）
    //
    // 输出 = 4 个纯数据文件（产物目录 dev/ai-schema-pack/，由 GateTool gen-schema-pack 命令落盘）：
    //   schema.json     JSON Schema（draft 2020-12 方言；省略 $schema URL 以满足外放包零网络字符硬断言，
    //                   方言由 x-dialect 注解键声明）+ x-enum-whitelists（枚举/prefab 白名单）+ x-budget-rules
    //   vocabulary.md   参数词汇表（字段表/参数键表/枚举白名单/per-kind 必需键/预算规则/def_version）
    //   examples.json   模板示例（3 个原型种子，规范化 JSON = 技能码载体同口径）
    //   README.md       喂 AI 指引 + prompt 模板 + 版本说明（零 URL/网络记号）
    //
    // 铁律：
    //   1) 单一真源：枚举值/字段集/缺省/值域一律现取生成；真源加值而本文件不跟 → xUnit 锁红。
    //   2) 确定性：同真源同输入 → 逐字节同输出（无时间戳/随机/环境依赖；键序固定）。
    //   3) 零网络：产物不含 "http" 与 "://"（xUnit 断言）。
    //   4) 本片零校验逻辑新造：schema 只描述不校验；权威校验 = 04 lint（导入双闸 15a 已实装；保存即投稿
    //      走 14 治理写门 v3.2 第 6 步已实装，README §7 描述现行链路）。
    //   5) 本片无每帧路径、无 catch 语句（Gate b 棘轮零扰动），无需每帧 catch once 闩。
    // ============================================================================================

    /// <summary>AI 辅助创作外放包生成器（纯函数，确定性输出）。</summary>
    public static class SkillSchemaExporter
    {
        /// <summary>产物目录名（相对仓库根的 dev/ 下）。</summary>
        public const string PackDirName = "ai-schema-pack";

        /// <summary>外放包文件清单（固定顺序，xUnit 锁定）。</summary>
        public static readonly IReadOnlyList<string> OutputFileNames = new[]
        {
            "schema.json", "vocabulary.md", "examples.json", "README.md"
        };

        /// <summary>模板示例填写的占位武魂（真实创建时由玩家替换；README 注明）。</summary>
        public const string ExampleWuhunId = "w01";

        /// <summary>模板示例数量（README 计数注记与 xUnit 锁的真源 = s_examples.Length；禁手写数字）。</summary>
        public static int TemplateExampleCount { get { return s_examples.Length; } }

        /// <summary>JSON Schema 方言标注（省略 $schema URL 以保零网络字符；README 说明）。</summary>
        public const string SchemaDialectLabel = "draft 2020-12（本文件省略 $schema URL 以满足外放包零网络字符要求；语义照 2020-12 方言解读）";

        // ============================================================================================
        // 全部产物
        // ============================================================================================

        /// <summary>构建 4 个产物文件内容（文件名 → UTF-8 文本；键集 = <see cref="OutputFileNames"/>）。</summary>
        public static Dictionary<string, string> BuildAllFiles()
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            files["schema.json"] = BuildSchemaJson();
            files["vocabulary.md"] = BuildVocabularyMd();
            files["examples.json"] = BuildExamplesJson();
            files["README.md"] = BuildReadmeMd();
            return files;
        }

        // ============================================================================================
        // schema.json
        // ============================================================================================

        public static string BuildSchemaJson()
        {
            var top = new List<KeyValuePair<string, string>>(12);
            top.Add(P("title", Str("魂环修炼自定义技能定义 SkillDefV3")));
            top.Add(P("description", Str("SkillDefV3 规范化 JSON 结构的描述性 schema。缺省值见各字段 default；" +
                "权威校验 = 游戏内 04 lint（导入侧治理闸），本 schema 只描述不校验；字段可省略（省略即缺省）。")));
            top.Add(P("x-dialect", Str(SchemaDialectLabel)));
            top.Add(P("x-schema-pack-version", Str("1")));
            top.Add(P("x-def-version", Int(SkillDefV3Migrator.CurrentDefVersion)));
            top.Add(P("x-generated-from", Str("src/Core/SkillDefV3.cs SkillDefFieldMetaTable（G13 控件元数据）" +
                " + src/Core/SkillV2Enums.cs 线名真源；由 src/Core/SkillSchemaExporter.cs 现取生成")));
            top.Add(P("type", Str("object")));
            top.Add(P("properties", TopLevelPropertiesJson()));
            top.Add(P("x-enum-whitelists", EnumWhitelistsJson()));
            top.Add(P("x-enum-notes", EnumNotesJson()));
            top.Add(P("x-budget-rules", BudgetRulesJson()));
            return ObjOrdered(top);
        }

        // ---- 字段树：把 G13 扁平路径（嵌套用 `.`、数组元素用 `[]`）重建为嵌套结构 ----

        private sealed class SchemaNode
        {
            public string Name = "";
            public bool IsArray;
            public SkillDefFieldMeta Meta;
            public readonly List<SchemaNode> Children = new List<SchemaNode>();
        }

        private static SchemaNode BuildFieldTree()
        {
            var root = new SchemaNode();
            foreach (var meta in SkillDefFieldMetaTable.All)
            {
                InsertField(root, meta.Field, meta);
            }
            return root;
        }

        private static void InsertField(SchemaNode root, string path, SkillDefFieldMeta meta)
        {
            string[] segs = path.Split('.');
            var cur = root;
            for (int i = 0; i < segs.Length; i++)
            {
                string seg = segs[i];
                bool arr = seg.EndsWith("[]", StringComparison.Ordinal);
                string name = arr ? seg.Substring(0, seg.Length - 2) : seg;
                SchemaNode next = null;
                for (int c = 0; c < cur.Children.Count; c++)
                {
                    // 同名即同节点（顶层字段名 X 与数组段 X[] 指向同一 JSON 键，如 modifiers / modifiers[]）；
                    // 数组段提升 IsArray，绝不造两个同名兄弟节点。
                    if (string.Equals(cur.Children[c].Name, name, StringComparison.Ordinal))
                    {
                        next = cur.Children[c];
                        break;
                    }
                }
                if (next == null)
                {
                    next = new SchemaNode { Name = name, IsArray = arr };
                    cur.Children.Add(next);
                }
                else if (arr)
                {
                    next.IsArray = true;
                }
                cur = next;
            }
            cur.Meta = meta;
        }

        private static SchemaNode FindChild(SchemaNode node, string name)
        {
            for (int i = 0; i < node.Children.Count; i++)
            {
                if (string.Equals(node.Children[i].Name, name, StringComparison.Ordinal)) return node.Children[i];
            }
            return null;
        }

        /// <summary>顶层 properties：键序 = TopLevelFieldNames（与 SkillDefV3Json.Serialize 键序同一真源）。</summary>
        private static string TopLevelPropertiesJson()
        {
            var tree = BuildFieldTree();
            var ordered = new List<SchemaNode>(SkillDefFieldMetaTable.TopLevelFieldNames.Count);
            for (int i = 0; i < SkillDefFieldMetaTable.TopLevelFieldNames.Count; i++)
            {
                var child = FindChild(tree, SkillDefFieldMetaTable.TopLevelFieldNames[i]);
                ordered.Add(child); // 缺失由 xUnit 锁（TopLevelFieldNames 与 meta 顶层字段一一对应）
            }
            return PropertiesObject(ordered);
        }

        /// <summary>有序对象拼接（不排序；确定性靠固定的构建顺序）。</summary>
        private static string PropertiesObject(List<SchemaNode> children)
        {
            var sb = new StringBuilder(256);
            sb.Append('{');
            for (int i = 0; i < children.Count; i++)
            {
                if (i > 0) sb.Append(',');
                MiniJson.Esc(children[i].Name, sb);
                sb.Append(':');
                sb.Append(NodeJson(children[i]));
            }
            sb.Append('}');
            return sb.ToString();
        }

        private static string NodeJson(SchemaNode node)
        {
            if (node == null) return "{}";
            var pairs = new List<KeyValuePair<string, string>>(8);

            if (node.Children.Count == 0)
            {
                // 叶：全部约束来自 G13 元数据
                pairs.Add(P("type", Str(JsonTypeOf(node.Meta.ValueType))));
                AppendLeafConstraints(pairs, node.Meta);
                return ObjOrdered(pairs);
            }

            // 容器（数组 items = 子字段对象；对象 properties = 子字段）
            pairs.Add(P("type", Str(node.IsArray ? "array" : "object")));
            if (node.Children.Count > 0)
            {
                if (node.IsArray)
                {
                    pairs.Add(P("items", ItemsObject(node.Children)));
                }
                else
                {
                    pairs.Add(P("properties", PropertiesObject(node.Children)));
                }
            }
            AppendAnnotations(pairs, node.Meta);
            return ObjOrdered(pairs);
        }

        private static string ItemsObject(List<SchemaNode> children)
        {
            return "{\"type\":\"object\",\"properties\":" + PropertiesObject(children) + "}";
        }

        private static void AppendLeafConstraints(List<KeyValuePair<string, string>> pairs, SkillDefFieldMeta meta)
        {
            var range = meta.RangeSpec ?? SkillDefFieldRange.None;

            // 枚举白名单（现取 RangeSpec.Allowed；同一白名单亦是 x-enum-whitelists 与 lint 的消费源）
            if (meta.ValueType == SkillDefValueType.Enum && range.Allowed.Count > 0)
            {
                pairs.Add(P("enum", StrArray(range.Allowed)));
            }

            // 数值值域（现取 RangeSpec.Min/Max/Step）
            if (range.HasNumericBounds)
            {
                if (range.Min.HasValue) pairs.Add(P("minimum", Num(range.Min.Value)));
                if (range.Max.HasValue) pairs.Add(P("maximum", Num(range.Max.Value)));
            }
            if (range.Step.HasValue)
            {
                pairs.Add(P("x-step", Num(range.Step.Value)));
            }

            // 缺省（现取 meta.Default；bool/数字转 JSON 字面量，字符串保留原样）
            string defaultJson = DefaultJsonOf(meta);
            if (defaultJson != null) pairs.Add(P("default", defaultJson));

            AppendAnnotations(pairs, meta);
        }

        private static void AppendAnnotations(List<KeyValuePair<string, string>> pairs, SkillDefFieldMeta meta)
        {
            if (meta == null) return;
            pairs.Add(P("x-control", Str(ControlWire(meta.ControlKind))));
            // 积分片 b（C6 条件序列化）：boost_kind / boost_points / over_absorb_year 这类键**缺省不写**
            // （内置库 1082 条逐字节哈希不变的前提）。schema 上显式标注，AI 与看代码的人才知道
            // 「不写这个键」合法且等价于缺省——而不是漏字段；本地 round-trip 也不得擅自补键。
            if (SkillDefFieldMetaTable.IsConditionalTopLevel(meta.Field))
            {
                pairs.Add(P("x-omit-when-default", "true"));
            }
            string label = HumanLabel(meta);
            if (label.Length > 0) pairs.Add(P("x-label", Str(label)));
            string rangeNote = meta.Range ?? "";
            if (rangeNote.Length > 0 && !string.Equals(rangeNote, label, StringComparison.Ordinal))
            {
                pairs.Add(P("x-note", Str(rangeNote)));
            }
        }

        /// <summary>字段中文说明：编辑器 UI 标签同源；无标签时回退 G13 人话值域串。</summary>
        private static string HumanLabel(SkillDefFieldMeta meta)
        {
            string label = SkillForgeFieldLabels.Field(meta.Field);
            if (!string.Equals(label, meta.Field, StringComparison.Ordinal)) return label;
            return meta.Range ?? "";
        }

        private static string JsonTypeOf(SkillDefValueType vt)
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
                default: return "string";
            }
        }

        private static string ControlWire(SkillDefControlKind k)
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
                default: return "text";
            }
        }

        /// <summary>G13 Default 字符串 → JSON 字面量（null = 不输出 default 键）。</summary>
        private static string DefaultJsonOf(SkillDefFieldMeta meta)
        {
            switch (meta.ValueType)
            {
                case SkillDefValueType.Bool:
                    return string.Equals(meta.Default, "true", StringComparison.Ordinal) ? "true" : "false";
                case SkillDefValueType.Int:
                    int iv;
                    return int.TryParse(meta.Default, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv)
                        ? iv.ToString(CultureInfo.InvariantCulture) : null;
                case SkillDefValueType.Float:
                    float fv;
                    return float.TryParse(meta.Default, NumberStyles.Float, CultureInfo.InvariantCulture, out fv)
                        && !float.IsNaN(fv) && !float.IsInfinity(fv) ? Num(fv) : null;
                case SkillDefValueType.String:
                case SkillDefValueType.Enum:
                    return Str(meta.Default ?? "");
                default:
                    return null; // Object / Array：缺省 {} / [] 无信息量，省略
            }
        }

        // ---- 枚举白名单（31 张表，全部现取；m13 新增 summon_unit，G18 W3-3 新增 modifier_tag，G21 C3-4 新增 finisher_trigger，
        //      G24 C4-4 新增 combo_trigger） ----

        private sealed class EnumSource
        {
            public readonly string Key;
            public readonly Func<IReadOnlyList<string>> Fetch;

            public EnumSource(string key, Func<IReadOnlyList<string>> fetch)
            {
                Key = key;
                Fetch = fetch;
            }
        }

        private static readonly EnumSource[] s_enumSources = new EnumSource[]
        {
            new EnumSource("targeting", () => SkillV2Enums.TargetingNames),
            new EnumSource("delivery", () => SkillV2Enums.DeliveryNames),
            new EnumSource("payload_kind", () => SkillV2Enums.PayloadKindNames),
            new EnumSource("special_handler", () => SkillV2Enums.SpecialHandlerNames),
            new EnumSource("passive_mode", () => SkillV2Enums.PassiveModeNames),
            new EnumSource("passive_trigger", () => SkillV2Enums.PassiveTriggerNames),
            new EnumSource("projectile_pattern", () => SkillV2Enums.ProjectilePatternNames),
            new EnumSource("damage_type", () => SkillDamageTypeVocabulary.Names),
            new EnumSource("debuff_kind", () => SkillDebuffVocabulary.Names),
            new EnumSource("buff_stat", () => SkillBuffVocabulary.Names),
            new EnumSource("resource_kind", () => SkillResourceVocabulary.Names),
            new EnumSource("cleanse_scope", () => SkillCleanseVocabulary.Names),
            new EnumSource("school", () => SkillDefV3Wire.Schools),
            new EnumSource("curve_kind", () => SkillDefV3Wire.CurveKindNames),
            new EnumSource("window_type", () => SkillDefV3Wire.WindowTypeNames),
            new EnumSource("repeat_mode", () => SkillDefV3Wire.RepeatModeNames),
            new EnumSource("weapon_filter", () => SkillDefV3Wire.WeaponFilterNames),
            new EnumSource("condition_kind", () => SkillDefV3Wire.ConditionKindNames),
            new EnumSource("phase_hook_phase", () => SkillDefV3Wire.PhaseHookPhases),
            // F11：外放 schema 给的是**可写形式**（全小写 / 蛇形小写，含空哨兵 = 未设），
            // 照抄必不红——原 PrefabNames 是 Unity 精确名（SwordIron/AxeGold），照写会被语法层/lint 判红。
            new EnumSource("projectile_prefab", () => SkillVanillaProjectileCatalog.ParamOptions),
            new EnumSource("weapon_prefab", () => SkillVanillaWeaponCatalog.ParamOptions),
            // m13：「工坊 `summon:unit=` 可选真单位怪池」（值域单源 SkillSummonUnitCatalog，与 lint/下拉/运行时同一张表）
            new EnumSource("summon_unit", () => SkillSummonUnitCatalog.PrefabNames),
            // G21（C3-4）：处决触发维度（词表真源 = SkillFinisherRules.TriggerNames，经 SkillDefV3Wire 转调；禁在此手抄三词）
            new EnumSource("finisher_trigger", () => SkillDefV3Wire.FinisherTriggerNames)
        };

        private static string EnumWhitelistsJson()
        {
            var sb = new StringBuilder(256);
            sb.Append('{');
            for (int i = 0; i < s_enumSources.Length; i++)
            {
                if (i > 0) sb.Append(',');
                MiniJson.Esc(s_enumSources[i].Key, sb);
                sb.Append(':');
                sb.Append(StrArray(s_enumSources[i].Fetch()));
            }
            sb.Append('}');
            return sb.ToString();
        }

        private static string EnumNotesJson()
        {
            var pairs = new List<KeyValuePair<string, string>>(3);
            pairs.Add(P("special_handler", Str("白名单只列 " + SkillV2Enums.SpecialHandlerNames.Count.ToString(CultureInfo.InvariantCulture) + " 个真实钩子；空字符串或 none 均表示无钩子。")));
            pairs.Add(P("targeting", Str("白名单含 none：none = 瞄准阶段缺失（卡片流不完整），04 lint 判红（SkillV2Enums 口径），AI 勿选。")));
            pairs.Add(P("delivery", Str("白名单含 none：none = 投送阶段缺失（卡片流不完整），04 lint 判红（SkillV2Enums 口径），AI 勿选；swing_launch（挥砍释放）是追加在第 11 位的**正常形态**（位于 none 之后、序数稳定优先），不是阶段缺失哨兵，可正常选择。")));
            // G21（C3-4）：finisher_window 的值域/钳制/总帽口径全部从 Core 常量/元数据现取（禁手抄第二份）。
            // 阈值与倍率的值域优先取字段元数据 RangeSpec（与 schema properties 同源同值）。
            SkillDefFieldMeta hpMeta, multiplierMeta;
            SkillDefFieldMetaTable.TryGet("finisher_window.hp_threshold", out hpMeta);
            SkillDefFieldMetaTable.TryGet("finisher_window.multiplier", out multiplierMeta);
            string hpMin = Num(hpMeta != null && hpMeta.RangeSpec.Min.HasValue ? hpMeta.RangeSpec.Min.Value : 0f);
            string hpMax = Num(hpMeta != null && hpMeta.RangeSpec.Max.HasValue ? hpMeta.RangeSpec.Max.Value : 1f);
            string mulMin = Num(multiplierMeta != null && multiplierMeta.RangeSpec.Min.HasValue
                ? multiplierMeta.RangeSpec.Min.Value : SkillFinisherRules.MultiplierMin);
            string mulMax = Num(multiplierMeta != null && multiplierMeta.RangeSpec.Max.HasValue
                ? multiplierMeta.RangeSpec.Max.Value : SkillFinisherRules.MultiplierMax);
            pairs.Add(P("finisher_trigger", Str(
                "finisher_window.trigger 只许取本词表 " + SkillFinisherRules.TriggerNames.Count.ToString(CultureInfo.InvariantCulture)
                + " 项（staggered=目标处于原版削韧硬直；low_hp=目标 HP/MaxHP 严格小于"
                + " finisher_window.hp_threshold；either=任一成立；缺省项为词表首项）。"
                + "multiplier 取 " + mulMin + ".." + mulMax
                + "（" + Num(SkillFinisherRules.NeutralFactor) + " = 中性；越界硬钳到端点；NaN/±Inf/≤0 视为脏值，运行时回落中性且 lint 判红）。"
                + "hp_threshold 是**比例** " + hpMin + ".." + hpMax + "（缺省 " + Num(SkillFinisherRules.DefaultHpThreshold)
                + "；运行时 >1 会按百分比理解，如 1.5 = 1.5%、30 = 30%，但声明值域是比例 ⇒ lint 对 >1 判红）。"
                + "cost 只计预算（不进魂力，≥0 且须有限；仅 enabled=true 时计入成本折减）。"
                + "折入后的目标池钳制单源 = SkillFinisherRules（legacy 退役批·R2 删改造槽后本键自成一池）。"
                + "enabled=false 或键缺失 = 旧行为（因子位级中性）。")));
            return ObjOrdered(pairs);
        }

        /// <summary>预算公式（label, formula）单一真源表：x-budget-rules 与 vocabulary 第 5 节两处消费；
        /// 公式系数与 SkillForgeBudget 真源一致（xUnit 从 SkillForgeBudget.cs 提取系数字面量断言）。</summary>
        private sealed class BudgetFormulaEntry
        {
            public readonly string Key;     // x-budget-rules JSON 键
            public readonly string Label;   // vocabulary 行首中文标签
            public readonly string Formula; // 共享公式人话文本（禁两处各写一份）

            public BudgetFormulaEntry(string key, string label, string formula)
            {
                Key = key;
                Label = label;
                Formula = formula;
            }
        }

        private static readonly BudgetFormulaEntry[] s_budgetFormulas = new[]
        {
            new BudgetFormulaEntry("remaining", "剩余积分",
                "额度（基础分 + 正常年份积分 + 超限额外积分） + 产分 − 耗分；**可负**（负 = 余额不足：lint 红 budget_over，保存 / 投稿 / 分享码导入一律拦截；施放不拦）"),
            new BudgetFormulaEntry("quota", "额度",
                "基础分 " + Num(SkillIntegralRates.BasicScore) + " + 正常年份基数 " + Num(SkillIntegralRates.NormalYearQuotaBase)
                + " × T(年)（T(年) = 怪物生命倍率 × 伤害倍率，MonsterScalingRules 单源、默认曲线 0.35 / 0.15）；"
                + "超限年份 > 该档上限时：正常年份积分 = 正常年份基数 × T(该档上限)、超限额外积分 = 超限基数 " + Num(SkillIntegralRates.OverQuotaBase)
                + " × 档位权重（四档 13/21/31/55÷55，R = 超限年份 ÷ 该档上限，R≤1 ⇒ 0）；"
                + "超限额外积分**专款专用**：只能用来买额外强化项 boost_points，不能买结构参数（R2 乙）"),
            new BudgetFormulaEntry("credits", "产分",
                "cd÷" + Num(SkillIntegralRates.CdSecondsPerPoint) + " + cost_hp÷" + Num(SkillIntegralRates.HpCostPerPoint)
                + " + cost_spirit÷" + Num(SkillIntegralRates.SpiritCostPerPoint)
                + " + cost_stamina÷" + Num(SkillIntegralRates.StaminaCostPerPoint)
                + " + 引导时长÷" + Num(SkillIntegralRates.ChannelSecondsPerPoint)
                + " + 引导扣魂÷" + Num(SkillIntegralRates.DrainSpiritPerPoint) + "×秒 + 扣血÷" + Num(SkillIntegralRates.DrainHpPerPoint)
                + "×秒 + 扣体力÷" + Num(SkillIntegralRates.DrainStaminaPerPoint) + "×秒"
                + " + 区域扣费百分比制（魂 " + Num(SkillIntegralRates.ZoneSpiritPctPerPoint) + "%/秒、血 "
                + Num(SkillIntegralRates.ZoneHpPctPerPoint) + "%/秒、体 " + Num(SkillIntegralRates.ZoneStaminaPctPerPoint) + "%/秒 各 +1/秒）"
                + "；风险放大器（锁定×" + Num(SkillIntegralRates.AmplifierLocked) + " / 撑满×" + Num(SkillIntegralRates.AmplifierHoldFull)
                + " / 慢速×" + Num(SkillIntegralRates.AmplifierSlow) + "）乘引导产分，区域扣费不乘；物品/冷却共享组不计价（免费）"),
            new BudgetFormulaEntry("cost", "耗分",
                "Σ效果块（11 块全参数：伤害当量池 D（瞬发 scale + DoT 每跳倍率×跳数×" + Num(SkillIntegralRates.DotEquivalentDiscount)
                + " + 赋能载荷×触发×弹射 + 投射物 scale×shots）合并只过一次免费档 " + Num(SkillIntegralRates.DamageFreeEquivalent)
                + " 当量，之后每 1.0 当量 −" + Num(SkillIntegralRates.DamageCostPerEquivalent)
                + " 分；附削韧/击退/处决线、增益逐属性÷分母、减益 slow÷" + Num(SkillIntegralRates.DebuffSlowDenominator) + " vuln÷" + Num(SkillIntegralRates.DebuffVulnDenominator)
                + " 控制按秒、治疗 hp" + Num(SkillIntegralRates.HealHpPerPoint) + "/魂" + Num(SkillIntegralRates.HealSpiritPerPoint)
                + "/体" + Num(SkillIntegralRates.HealStaminaPerPoint) + "、净化、冲刺、分担、反伤、召唤、传送）"
                + " + 目标几何（radius/length/width/angle/range 免费档+步进；range 缺写或 0 按不限距折算）"
                + " + 投送层（投射物 ×" + Num(SkillIntegralRates.ProjectileStrengthFactor) + " 强度系数 + 逐键参数费；区域/连锁逐键）"
                + " + 触发层（窗口时长/命中半径/弹射半径/地形倍率/受击窗口与次数）"
                + " + 根层 charges 额外层数×" + Num(SkillIntegralRates.ChargesPerExtraLayerCost) + "（C7 移出免费）"),
            new BudgetFormulaEntry("text_source", "文案真源",
                "逐字段积分费率（工坊参数表 ScoreRule 列）由费率单源表 SkillIntegralRates 生成；引擎计价只读同一组常量，文案与计价不得脱节")
        };

        private static string BudgetRulesJson()
        {
            var pairs = new List<KeyValuePair<string, string>>(2 + s_budgetFormulas.Length);
            pairs.Add(P("threshold", Num(SkillForgeBudget.DefaultThreshold)));
            for (int i = 0; i < s_budgetFormulas.Length; i++)
            {
                pairs.Add(P(s_budgetFormulas[i].Key, Str(s_budgetFormulas[i].Formula)));
            }
            pairs.Add(P("verdict", Str("剩余积分 < 0 = 余额不足（红：保存 / 投稿 / 分享码导入一律拦截；施放不拦）；阈值概念已退役，警告线恒 0；公式真源 = SkillForgeIntegralRules；导入时编辑器双闸预检（红拦黄不拦），保存即投稿时 14 治理闸 lint 红拒收")));
            return ObjOrdered(pairs);
        }

        // ============================================================================================
        // vocabulary.md
        // ============================================================================================

        public static string BuildVocabularyMd()
        {
            var sb = new StringBuilder(4096);
            sb.Append("# 魂环修炼自定义技能定义（SkillDefV3）参数词汇表\n\n");
            sb.Append("> 本文件由 `src/Core/SkillSchemaExporter.cs` 从 04 单元数据真源现取生成，勿手改；\n");
            sb.Append("> 同步锁见 tests/SkillSchemaExporterTests.cs（产物与导出器逐字节一致）。\n");
            sb.Append("> 关联文件：schema.json（JSON Schema）、examples.json（模板示例）、README.md（使用说明）。\n\n");

            // ---- 1. 字段词汇表（G13 每字段控件元数据） ----
            sb.Append("## 1. 字段词汇表（G13：每字段 type/default/range/control_kind）\n\n");
            sb.Append("JSON 路径用 `.` 分隔嵌套、`[]` 标注数组元素；类型列与 schema.json 的 type 同口径。\n\n");
            sb.Append("| JSON 路径 | 类型 | 缺省 | 值域 | 控件 | 说明 |\n");
            sb.Append("|---|---|---|---|---|---|\n");
            for (int i = 0; i < SkillDefFieldMetaTable.All.Count; i++)
            {
                var meta = SkillDefFieldMetaTable.All[i];
                sb.Append("| `").Append(meta.Field).Append("` | ");
                sb.Append(JsonTypeOf(meta.ValueType)).Append(" | ");
                sb.Append(DefaultCell(meta)).Append(" | ");
                sb.Append(MdEsc(meta.Range ?? "")).Append(" | ");
                sb.Append(ControlWire(meta.ControlKind)).Append(" | ");
                sb.Append(MdEsc(HumanLabel(meta))).Append(" |\n");
            }

            // ---- 2. 枚举白名单 ----
            sb.Append("\n## 2. 枚举白名单（与 schema.json 的 x-enum-whitelists 同源同值）\n\n");
            for (int i = 0; i < s_enumSources.Length; i++)
            {
                var names = s_enumSources[i].Fetch();
                sb.Append("### ").Append(s_enumSources[i].Key).Append("（").Append(names.Count.ToString(CultureInfo.InvariantCulture)).Append(" 项）\n\n");
                sb.Append("`");
                for (int n = 0; n < names.Count; n++)
                {
                    if (n > 0) sb.Append("` `");
                    sb.Append(names[n]);
                }
                sb.Append("`\n\n");
            }
            sb.Append("> special_handler：空字符串或 `none` 均表示无钩子；白名单只列 ")
              .Append(SkillV2Enums.SpecialHandlerNames.Count.ToString(CultureInfo.InvariantCulture))
              .Append(" 个真实钩子。\n");
            sb.Append("> none 口径注记：targeting 白名单 ")
              .Append(SkillV2Enums.TargetingNames.Count.ToString(CultureInfo.InvariantCulture))
              .Append(" 项（比 04 spec 旧口径「瞄准 8」多一个 `none`）/ delivery 白名单 ")
              .Append(SkillV2Enums.DeliveryNames.Count.ToString(CultureInfo.InvariantCulture))
              .Append(" 项（比旧口径「投送 9」多两项：`none` 哨兵 + 追加的 `swing_launch`）——`none` = 阶段缺失（targeting=none / delivery=none，卡片流不完整），04 lint 判红，AI 生成时勿选；`swing_launch`（挥砍释放）是正常形态，可正常使用。\n");
            // m13（三审 Spec G1）：summon_unit 表的取值是 Unity 规范名（带大写），但效果块参数值语法只收
            // 小写标识符（a-z0-9_）⇒ 写进 `summon:unit=` 必须用全小写形式，运行时由 SkillSummonUnitCatalog.TryNormalize 还原。
            sb.Append("> summon_unit 口径注记：本表列出 Unity 规范名；**写进 `summon:unit=` 必须用全小写**（")
              .Append(string.Join("/", SummonUnitWritableNames()))
              .Append("）——效果块参数值语法只收小写标识符，运行时由 `SkillSummonUnitCatalog.TryNormalize` 还原成规范名；留空/缺键 = 幻影。\n\n");

            // ---- 3. 参数键词汇表 ----
            sb.Append("## 3. 参数键词汇表（键名/中文/值域提示；真源 = SkillParamRules 各键白名单）\n\n");
            AppendParamKeyTable(sb, "target_params 键（目标形状/过滤/排序）", SkillParamRules.TargetParamKeys);
            AppendParamKeyTable(sb, "delivery_params 键（投送形态参数）", SkillParamRules.DeliveryParamKeys);
            // legacy 退役批·R4c：载荷域用 PayloadParamKey（`pattern` 两域共享，载荷域文案要说「仅旧库解析」而不是投送域口径）
            AppendParamKeyTable(sb, "payload 内联参数键（效果块 params）", SkillParamRules.PayloadParamKeys, payloadDomain: true);
            AppendParamKeyTable(sb, "condition 参数键（G39 条件 params）", SkillParamRules.ConditionKeys);
            AppendParamKeyTable(sb, "被动 effects 键（mode=permanent 等常驻效果槽位）", SkillParamRules.EffectKeys);
            AppendPassiveEffectConstraintTable(sb);

            // ---- 4. per-kind / per-shape 必需键 ----
            sb.Append("\n## 4. per-kind / per-shape 必需键（缺键 = lint 红；真源 = PayloadRequiredKeys / DeliveryRequiredKeys）\n\n");
            AppendPayloadRequiredKeys(sb);
            AppendDeliveryRequiredKeys(sb);

            // ---- 5. 预算规则 ----
            sb.Append("\n## 5. 积分计价规则（真源 = SkillForgeIntegralRules / SkillIntegralRates）\n\n");
            sb.Append("- 警告线：0（剩余积分 < 0 ⇒ 红：保存 / 投稿 / 分享码导入拦截；施放不拦；阈值概念已退役）\n");
            for (int i = 0; i < s_budgetFormulas.Length; i++)
            {
                sb.Append("- ").Append(s_budgetFormulas[i].Label).Append(" = ").Append(s_budgetFormulas[i].Formula).Append("\n");
            }
            sb.Append("- 导入时编辑器双闸预检（红拦黄不拦），保存即投稿时 14 治理闸 lint 红拒收\n");

            // ---- 6. def_version ----
            sb.Append("\n## 6. def_version\n\n");
            sb.Append("- 当前值：").Append(SkillDefV3Migrator.CurrentDefVersion.ToString(CultureInfo.InvariantCulture))
              .Append("（真源 SkillDefV3Migrator.CurrentDefVersion）\n");
            sb.Append("- 字段缺省：1（G13 元数据 def_version.default；只读，≥1）。新生成的定义请写当前值 ")
              .Append(SkillDefV3Migrator.CurrentDefVersion.ToString(CultureInfo.InvariantCulture)).Append("。\n");

            return sb.ToString();
        }

        private static string DefaultCell(SkillDefFieldMeta meta)
        {
            if (meta.ValueType == SkillDefValueType.String || meta.ValueType == SkillDefValueType.Enum)
            {
                if ((meta.Default ?? "").Length == 0) return "（空串）";
                return MdEsc(meta.Default);
            }
            return MdEsc(meta.Default ?? "");
        }

        /// <summary>
        /// m13：召唤真单位怪池的**可写入形式**（全小写）——单源 <see cref="SkillSummonUnitCatalog.ParamOptions"/>，
        /// 去掉首项空哨兵（幻影）。用途：vocabulary 的 summon_unit 口径注记（禁手写名单副本）。
        /// </summary>
        private static IReadOnlyList<string> SummonUnitWritableNames()
        {
            IReadOnlyList<string> options = SkillSummonUnitCatalog.ParamOptions;
            var list = new List<string>(options.Count);
            for (int i = 0; i < options.Count; i++)
            {
                if (string.IsNullOrEmpty(options[i])) continue;   // 首项 = 空哨兵（幻影）
                list.Add(options[i]);
            }
            return list;
        }

        /// <summary>
        /// 被动 effects 逐键写侧约束（帽 + 键数递减 + 耗分费率；真源 = <see cref="PassiveSlotKeys"/> /
        /// <see cref="PassiveEffectRates"/>，禁手抄）。批 5（spec passive-balance §9）。
        /// </summary>
        private static void AppendPassiveEffectConstraintTable(StringBuilder sb)
        {
            int maxRows = SkillParamRules.MaxPassiveEffects;
            sb.Append("### 被动 effects 逐键写侧帽与耗分费率（真源 = PassiveSlotKeys / PassiveEffectRates）\n\n");
            sb.Append("> 属性行数上限 ").Append(maxRows.ToString(CultureInfo.InvariantCulture))
              .Append(" 行；实际帽 = 基础帽 × 键数系数（");
            for (int n = 1; n <= maxRows; n++)
            {
                if (n > 1) sb.Append(" / ");
                sb.Append(n.ToString(CultureInfo.InvariantCulture)).Append(" 行 ×")
                  .Append(PassiveSlotKeys.CountFactor(n).ToString("0.###", CultureInfo.InvariantCulture));
            }
            sb.Append("）；越帽在解析层直接拒收（工坊新增行/改行同判据）。");
            sb.Append("基础帽（2026-12-25 F2）：百分比类 ")
              .Append(PassiveSlotKeys.PercentDeclaredCapBase.ToString("0.###", CultureInfo.InvariantCulture))
              .Append("、定值类 = 内置最大值 × ")
              .Append(PassiveSlotKeys.FlatDeclaredCapMultiplier.ToString("0.###", CultureInfo.InvariantCulture))
              .Append("；耗分 = ").Append(PassiveEffectRates.ProgressiveRuleText())
              .Append("，再×触发折扣×触发几率×作用域折扣。");
            sb.Append("耗分费率 α=1.00 校准，可在 cfg [治理-被动费率] 逐键覆盖。\n\n");
            sb.Append("| 键 | 中文 | 基础帽 | 耗分费率(分/单位) | 内置最大 | 备注 |\n|---|---|---|---|---|---|\n");
            IReadOnlyList<PassiveEffectRate> rows = PassiveEffectRates.All;
            for (int i = 0; i < rows.Count; i++)
            {
                PassiveEffectRate row = rows[i];
                float baseCap;
                if (!PassiveSlotKeys.TryGetDeclaredCapBase(row.Wire, out baseCap))
                {
                    throw new InvalidOperationException("费率行不在被动键→槽表里：" + row.Wire);
                }
                sb.Append("| `").Append(row.Wire).Append("` | ");
                sb.Append(MdEsc(ForgeStatVocabulary.LabelOf(row.Wire))).Append(" | ");
                // 帽对称（|value| ≤ 帽）：正负两个方向同一顶帽（批次 1 口径，`stamina_cost_pct` 负值=收益也走这里）
                sb.Append("±").Append(baseCap.ToString("0.###", CultureInfo.InvariantCulture)).Append(" | ");
                sb.Append(PassiveEffectRates.DefaultRate(row.Wire).ToString("0.####", CultureInfo.InvariantCulture)).Append(" | ");
                sb.Append(row.DoseMaxBuiltin.ToString("0.###", CultureInfo.InvariantCulture)).Append(" | ");
                sb.Append(MdEsc(row.Note)).Append(" |\n");
            }
            // 别名行单列（不在费率表里，但写进 effects 是合法的）：不说清楚会被当成免费绕过口
            sb.Append("\n> 别名：`attack_pct` 不在上表（它与 `damage_pct` 同槽）——帽子/费率/键数系数全部继承 `damage_pct`，写它不等于免费。\n");
            sb.Append("| `attack_pct` | 攻击加成（伤害同义） | ±")
              .Append(PassiveSlotKeys.DeclaredCapBase(PassiveSlot.DamagePct).ToString("0.###", CultureInfo.InvariantCulture))
              .Append(" | ").Append(PassiveEffectRates.Rate("attack_pct").ToString("0.####", CultureInfo.InvariantCulture))
              .Append(" | 同 damage_pct | 同槽累加（与 damage_pct 共用一次递减） |\n");
            sb.Append('\n');
        }

        private static void AppendParamKeyTable(StringBuilder sb, string title, IReadOnlyList<string> keys, bool payloadDomain = false)
        {
            sb.Append("### ").Append(title).Append("\n\n");
            sb.Append("| 键 | 中文 | 值域提示 |\n|---|---|---|\n");
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                sb.Append("| `").Append(k).Append("` | ");
                sb.Append(MdEsc(payloadDomain
                    ? SkillForgeFieldLabels.PayloadParamKey(k)
                    : SkillForgeFieldLabels.ParamKey(k))).Append(" | ");
                sb.Append(MdEsc(SkillForgeFieldLabels.ParamRangeHint(k))).Append(" |\n");
            }
            sb.Append('\n');
        }

        private static void AppendPayloadRequiredKeys(StringBuilder sb)
        {
            foreach (SkillPayloadKind kind in Enum.GetValues(typeof(SkillPayloadKind)))
            {
                var reqs = PayloadRequiredKeys.ForKind(kind);
                if (reqs.Count == 0) continue;
                sb.Append("### payload kind = `").Append(SkillV2Enums.ToWire(kind)).Append("`\n\n");
                sb.Append("| 键 | 落种值 | 说明 |\n|---|---|---|\n");
                for (int i = 0; i < reqs.Count; i++)
                {
                    sb.Append("| `").Append(reqs[i].Key).Append("` | ");
                    sb.Append(MdEsc(reqs[i].DefaultValue)).Append(" | ");
                    sb.Append(MdEsc(reqs[i].Suggestion)).Append(" |\n");
                }
                sb.Append('\n');
            }
        }

        private static void AppendDeliveryRequiredKeys(StringBuilder sb)
        {
            foreach (SkillDelivery shape in Enum.GetValues(typeof(SkillDelivery)))
            {
                var reqs = DeliveryRequiredKeys.ForShape(shape);
                if (reqs.Count == 0) continue;
                sb.Append("### delivery shape = `").Append(SkillV2Enums.ToWire(shape)).Append("`\n\n");
                sb.Append("| 键 | 落种值 | 说明 |\n|---|---|---|\n");
                for (int i = 0; i < reqs.Count; i++)
                {
                    sb.Append("| `").Append(reqs[i].Key).Append("` | ");
                    sb.Append(MdEsc(reqs[i].DefaultValue)).Append(" | ");
                    sb.Append(MdEsc(reqs[i].Suggestion)).Append(" |\n");
                }
                sb.Append('\n');
            }
        }

        // ============================================================================================
        // examples.json（模板示例 = 原型模式种子；规范化 JSON 与技能码载体同口径）
        // ============================================================================================

        private sealed class ExampleSpec
        {
            public readonly string TemplateId;
            public readonly string TeachingNotes;

            public ExampleSpec(string templateId, string teachingNotes)
            {
                TemplateId = templateId;
                TeachingNotes = teachingNotes;
            }
        }

        /// <summary>示例清单（固定顺序 = 输出确定性；种子真源 = SkillDefV3TemplateSeeds.BuildArchetypes）。</summary>
        private static readonly ExampleSpec[] s_examples = new ExampleSpec[]
        {
            new ExampleSpec("CUST_weapon_meteor",
                "范围伤害：天降武器陨石（强攻）。示范 projectile 弹道 + 原版武器造型键 weapon_prefab（换斧/锤只改这一个值）+ 垂直下落 fall/spawn_height + 落地溅射 splash_radius；payload 的 type 用伤害类型白名单（fire）。"),
            new ExampleSpec("CUST_domain_execution",
                "控制组合：雷域处决（控制）。示范 persistent_zone 持续域（duration/tick_interval）+ apply_debuff（stat=slow，减益白名单）+ damage（type=lightning，stagger=2）；多效果块 = payloads 数组多项。"),
            new ExampleSpec("CUST_chain_lightning",
                "单体连锁：连锁雷链（强攻）。示范 chain_jump 连锁跳击（delivery_params.count 决定跳击次数）+ enemy_front_single 单体瞄准。")
        };

        public static string BuildExamplesJson()
        {
            var templates = SkillDefV3TemplateSeeds.BuildArchetypes();
            var items = new List<KeyValuePair<string, string>>(s_examples.Length);

            for (int i = 0; i < s_examples.Length; i++)
            {
                items.Add(new KeyValuePair<string, string>(s_examples[i].TemplateId, ExampleItemJson(templates, s_examples[i])));
            }

            var top = new List<KeyValuePair<string, string>>(4);
            top.Add(P("title", Str("SkillDefV3 模板示例（原型模式种子）")));
            top.Add(P("note", Str("wuhun_id=" + ExampleWuhunId + " 是示例占位，真实创建时换成玩家的武魂 id；" +
                "示例的 skill_id 是模板种子命名（CUST_ 前缀与 TMPL_/基线互不撞名），玩家自创技能按 README §4 用 dd_custom_ 前缀独立命名；def 的值是规范化技能定义 JSON（键序 Ordinal，与技能码载体同口径），" +
                "示例全部通过 04 lint（xUnit 锁定）。")));
            top.Add(P("def_version", Int(SkillDefV3Migrator.CurrentDefVersion)));
            top.Add(P("examples", ArrayJson(items)));
            return ObjOrdered(top);
        }

        private static string ExampleItemJson(List<SkillTemplate> templates, ExampleSpec spec)
        {
            SkillTemplate found = null;
            for (int i = 0; i < templates.Count; i++)
            {
                if (string.Equals(templates[i].Definition.SkillId, spec.TemplateId, StringComparison.Ordinal)) { found = templates[i]; break; }
            }
            if (found == null) throw new InvalidOperationException("模板示例种子缺失：" + spec.TemplateId);

            var def = found.Definition;
            def.WuhunId = ExampleWuhunId; // 示例占位（种子真源 wuhun_id 留空由实例化绑定，此处只为通过 lint 必填校验）

            string json = SkillDefV3Json.Serialize(def);
            var reader = new MiniJsonReader(json);
            reader.SkipWs();
            string raw;
            if (!reader.ReadRawValue(out raw)) throw new InvalidOperationException("示例序列化结果非法：" + spec.TemplateId);

            var pairs = new List<KeyValuePair<string, string>>(8);
            pairs.Add(P("skill_id", Str(def.SkillId)));
            pairs.Add(P("template_id", Str(found.Id)));
            pairs.Add(P("name", Str(def.Name)));
            pairs.Add(P("category", Str(SkillTemplateWire.CategoryToWire(found.Meta.Category))));
            pairs.Add(P("school", Str(def.School)));
            pairs.Add(P("preview", Str(found.Meta.Preview)));
            pairs.Add(P("teaching_notes", Str(spec.TeachingNotes)));
            pairs.Add(P("def", raw));
            return ObjOrdered(pairs);
        }

        // ============================================================================================
        // README.md
        // ============================================================================================

        public static string BuildReadmeMd()
        {
            var sb = new StringBuilder(4096);
            sb.Append("# 魂环修炼 AI 辅助创作外放包（schema 包）\n\n");
            sb.Append("本包把「自定义技能定义（SkillDefV3）」的完整书写规范打包成 4 个纯数据文件（JSON + Markdown，零网络零依赖），\n");
            sb.Append("供玩家把规范喂给自己选用的对话 AI，让 AI 按规范直接生成技能定义 JSON（即「技能码」），再回游戏内导入。\n");
            sb.Append("AI 生成的是**数据定义**（非脚本、不在游戏内执行任何代码），导入 = 解码 → 编辑器双闸 lint 预检（黄非拦截）→ 填编辑器不落地；\n");
            sb.Append("保存即投稿时服务器侧净化钳制（ClampInPlace）+ 写门重判，钳制结果玩家可见（提示）。\n\n");
            sb.Append("> 本包由 `src/Core/SkillSchemaExporter.cs` 从 04 单元数据真源自动生成（单一真源，随版本同步），勿手改；\n");
            sb.Append("> 再生成命令：GateTool `gen-schema-pack <仓库根> <DouluoDalu.Core.dll 路径>`（`--check` 只校验不写盘）。\n\n");

            sb.Append("## 1. 文件清单\n\n");
            sb.Append("| 文件 | 作用 |\n|---|---|\n");
            sb.Append("| schema.json | JSON Schema（draft 2020-12 方言）+ 枚举/prefab 白名单 + 预算规则 |\n");
            sb.Append("| vocabulary.md | 参数词汇表：字段表/参数键表/白名单/per-kind 必需键/预算规则 |\n");
            sb.Append("| examples.json | ").Append(TemplateExampleCount.ToString(CultureInfo.InvariantCulture)).Append(" 个模板示例（规范化技能定义 JSON） |\n");
            sb.Append("| README.md | 本文件：如何喂 AI + prompt 模板 + 版本说明 |\n\n");

            sb.Append("## 2. 如何喂 AI\n\n");
            sb.Append("1. 把 schema.json、vocabulary.md、examples.json 三个文件的**全文**粘贴给对话 AI（一次全贴即可，无顺序要求）。\n");
            sb.Append("2. 用下面的 prompt 模板提出需求（中文或英文均可）。\n");
            sb.Append("3. AI 输出技能定义 JSON 后，**不要信任**——复制回游戏，导入时双闸逐字段 lint 预检（黄非拦截；含积分硬上限红 budget_over），\n");
            sb.Append("   保存即投稿时服务器侧净化钳制（ClampInPlace）+ 写门重判，钳制结果玩家可见（提示）。\n\n");

            sb.Append("## 3. prompt 模板\n\n");
            sb.Append("```text\n");
            sb.Append("你是 Valheim《魂环修炼》mod 的技能设计助手。我已提供 SkillDefV3 的 JSON Schema、\n");
            sb.Append("参数词汇表与模板示例。请只输出一个规范化的技能定义 JSON（对象，键序按 schema 的 properties）。\n");
            sb.Append("要求：skill_id 用 dd_custom_ 前缀的独立命名（不要写成 {武魂}_{A|P}{槽位} 这类基线形态，也不要与已有技能重名）；wuhun_id 用我指定的武魂；school 是六系之一\n");
            sb.Append("（强攻/敏攻/控制/防御/辅助/治疗）；所有枚举取值只许用 schema 白名单内的值；\n");
            sb.Append("参数键只许用 vocabulary.md 第 3 节列出的键；不要编造不存在的键或值。\n");
            sb.Append("我的需求：{在这里用一句话描述想要的技能，例如：单体高爆发火球，命中后减速敌人 3 秒}\n");
            sb.Append("```\n\n");

            sb.Append("## 4. 书写要点（与治理闸同口径）\n\n");
            sb.Append("- 每个字段可省略：省略 = 用 schema 中该字段的 default（缺省值）。\n");
            sb.Append("- 必填（lint 红拦截）：skill_id（非基线形态，建议 dd_custom_ 前缀；与基线/同库撞名另判红）、wuhun_id（归属武魂）、name（技能名）；主动技还必须填 school（六系）。\n");
            sb.Append("- 枚举取值只看 schema 白名单（x-enum-whitelists）与词汇表第 2 节；写错 = 红。\n");
            sb.Append("- targeting 白名单末尾的 `none` 与 delivery 白名单里的 `none` 都 = 阶段缺失（卡片流不完整），04 lint 判红，AI 不要选；\n");
            sb.Append("  delivery 白名单在 `none` **之后**还追加了第 11 项 `swing_launch`（挥砍释放）——那是正常形态、不是哨兵（序数稳定优先于「末尾是 none」）；\n");
            sb.Append("  白名单项数比 spec 旧口径（瞄准 8 / 投送 9）多出来的就是 `none`（两处各一个）与 `swing_launch`（delivery 一个）。\n");
            sb.Append("- 参数键只看词汇表第 3 节；每种 payload kind / delivery shape 的必需键见词汇表第 4 节，缺键 = 红。\n");
            sb.Append("- 预算（积分制，G28 已退役）：净分 = 剩余积分，可为负；剩余积分 < 0 = 红（保存 / 投稿 / 分享码导入拦截；施放不拦）；公式真源 = SkillForgeIntegralRules，完整公式见 vocabulary.md 第 5 节。\n");
            sb.Append("- def_version 请写当前值（见下方版本说明）；旧值读入走迁移器。\n");
            sb.Append("- JSON Schema 的权威语义 = 游戏内 04 lint；本包的 schema 是**描述性**文档（不设 required/additionalProperties 硬卡），\n");
            sb.Append("  最终判定以导入时的 lint 三色为准。\n\n");

            sb.Append("## 5. 示例说明\n\n");
            sb.Append("- examples.json 内 ").Append(TemplateExampleCount.ToString(CultureInfo.InvariantCulture)).Append(" 个示例（武器陨石/雷域处决/连锁雷链）全部通过 04 lint（xUnit 锁定），可作结构范本。\n");
            sb.Append("- 示例的 wuhun_id 填了占位值 `").Append(ExampleWuhunId).Append("`，真实创建时换成玩家武魂；teaching_notes 讲解各示例的示范点。\n\n");

            sb.Append("## 6. 版本说明\n\n");
            sb.Append("- 外放包版本（x-schema-pack-version）：1。\n");
            sb.Append("- def_version 当前值：**").Append(SkillDefV3Migrator.CurrentDefVersion.ToString(CultureInfo.InvariantCulture)).Append("**")
              .Append("（真源 SkillDefV3Migrator.CurrentDefVersion；新生成定义请写此值；字段缺省 1 只读 ≥1）。\n");
            sb.Append("- 本包随 04 元数据/枚举真源同步：真源加值而本包未重生成时，xUnit 锁与 GateTool --check 会红。\n\n");

            sb.Append("## 7. 导入与投稿链路（已实装：15a 导入 + v3.2 第 6 步保存即投稿）\n\n");
            sb.Append("- 导入（分享码 → 编辑器）：base64 解码 → 编辑器双闸 lint 预检（04 lint 三色，黄非拦截）→ 治理档 lint\n");
            sb.Append("  （skill_id 基线形态判红）→ 填编辑器（只填不落地，不入池）；导入零钳制——lint 预检不截断任何数值。\n");
            sb.Append("- 保存即投稿：房主/单人直接走 14 治理写服务（结构 → lint（含积分硬上限红 budget_over）→ limits → 入册 → 本地库写回，\n");
            sb.Append("  判据 = 积分剩余 < 0 ⇒ lint 红拒收，真源 SkillForgeIntegralRules）；客机先落本地库（作品保留）再投稿 RPC，服务器复用同一写门管线重判，\n");
            sb.Append("  回执经消息提示（投稿被拒不删本地作品）；保存即投稿时服务器侧净化钳制（ClampInPlace）+ 写门重判，\n");
            sb.Append("  钳制结果玩家可见（提示）。\n");
            sb.Append("- 审核队列已砍：投稿即入池、全服可见；房主事后可下架（被下架技能已学玩家施放会被快照门禁拒绝）。\n");
            sb.Append("- 技能码无信任豁免：AI 乱填 → lint 预检红拦黄非拦截 + 写门红字拒收/预算红字（玩家可见，说人话 + 建议值）；\n");
            sb.Append("  已入册定义由服务器侧净化钳制（ClampInPlace）+ 写门重判兜底，钳制结果玩家可见（提示）。\n\n");

            sb.Append("## 8. 零网络承诺\n\n");
            sb.Append("- 本包 4 个文件均为纯本地数据（JSON/Markdown），不含任何网址/网络记号；喂 AI 不需要本包联网。\n");
            sb.Append("- mod 本体亦零网络：AI 在 mod 外部由玩家自行选用。\n");

            return sb.ToString();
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

        /// <summary>数值字面量：整值无小数点（与 SkillDefFieldRange.Fmt 同口径）。</summary>
        private static string Num(float v)
        {
            if (v == (long)v) return ((long)v).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static string StrArray(IReadOnlyList<string> items)
        {
            var sb = new StringBuilder(128);
            sb.Append('[');
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Str(items[i] ?? ""));
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string ArrayJson(List<KeyValuePair<string, string>> items)
        {
            var sb = new StringBuilder(256);
            sb.Append('[');
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(items[i].Value);
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>Markdown 表格单元格转义（| 与换行；中文/反引号照原样）。</summary>
        private static string MdEsc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
