using System;

namespace DouluoDalu
{
    // ============================================================================================
    // ForgeFieldMeta：魂技工坊「重构后五层模型」的参数元数据**目标态**（纯核心层，零 Unity / 零第三方依赖）
    // 见 E:/tools/dd-backlog/skill-rewrite/spec-forge-ui-w1-meta-2026-12-09.md（v1.0 定稿）§2 / §3，
    // 设计依据 design-forge-ui-refactor-2026-12-08.md。
    //
    // 定位区分（防后人混淆，勿与下面两种表互相替代）：
    //   1) SkillDefFieldMetaTable（SkillDefV3.cs 旁，190 条）= **现役 v3 字段**的控件元数据（G13）。
    //   2) SkillForgeFieldSurfaces（fieldlab 波 3，若落地）= 描述「v3 现役字段的 UI 暴露面」。
    //   3) 本表 = 描述「重构后五层模型的**目标态参数面**」（设计定稿的新模型，不是现役 v3 的镜像）。
    //      两表并存，片 3 才做 schema 升级与迁移。
    //
    // 铁律：
    //   1) 本文件零枚举值 / 零字段集硬编码：全部内容在 ForgeFieldMetaTable（单源）。
    //   2) 零行为变化：本片新文件不被任何现有运行时消费点引用。
    //   3) 零 catch（Gate b 棘轮：新文件无基线条目，任何空/哑 catch 一条即红）。
    //   4) 不可变：全部属性只读、构造器赋值；表内条目一旦声明不得改（导出物逐字节锁兜底）。
    // ============================================================================================

    /// <summary>
    /// 参数控件类型（§2 定稿闭集）。文档生成器据此渲染「控件」列，片 5 编辑器据此选控件。
    /// </summary>
    public enum ForgeControlKind
    {
        /// <summary>滑块（连续数值，Min/Max 必填）。</summary>
        Slider,

        /// <summary>下拉（EnumValues 或 CatalogRef 必填其一）。</summary>
        Select,

        /// <summary>开关（0/1）。</summary>
        Toggle,

        /// <summary>数值输入框（可无 Min/Max；有则必填合法）。</summary>
        Number,

        /// <summary>自由文本。</summary>
        Text,

        /// <summary>复合控件（目前仅 damage.composition：开关+多行段）。</summary>
        Composite,

        /// <summary>不渲染：系统自动填值（Notes 写自动规则）。</summary>
        Hidden
    }

    /// <summary>下拉选项：(数据层 wire 值, 中文显示名)。文档生成器直接渲染中文，玩家不见英文键。</summary>
    public readonly struct ForgeEnumOption
    {
        public ForgeEnumOption(string wire, string label)
        {
            Wire = wire ?? "";
            Label = label ?? "";
        }

        /// <summary>数据层值（写进技能定义 JSON 的字符串）。</summary>
        public string Wire { get; }

        /// <summary>中文显示名（工坊下拉与文档同源）。</summary>
        public string Label { get; }
    }

    /// <summary>
    /// 单个参数元数据（不可变）。层名 / wire 键 / 中文名 / 控件 / 默认 / 值域 / 单位 / 显示条件 /
    /// 积分费率 / 枚举 / 目录引用 / 备注，逐字段见 §2 与 ForgeFieldMetaTable 表头说明。
    /// </summary>
    public sealed class ForgeFieldMeta
    {
        public ForgeFieldMeta(
            string layer,
            string field,
            string label,
            ForgeControlKind control,
            string defaultValue = null,
            float? min = null,
            float? max = null,
            string unit = null,
            string visibleWhen = null,
            string scoreRule = null,
            ForgeEnumOption[] enumValues = null,
            string catalogRef = null,
            string notes = null)
        {
            Layer = layer ?? "";
            Field = field ?? "";
            Label = label ?? "";
            Control = control;
            Default = defaultValue;
            Min = min;
            Max = max;
            Unit = unit;
            VisibleWhen = visibleWhen;
            ScoreRule = scoreRule;
            EnumValues = enumValues ?? s_emptyEnumValues;
            CatalogRef = catalogRef;
            Notes = notes;
        }

        private static readonly ForgeEnumOption[] s_emptyEnumValues = new ForgeEnumOption[0];

        /// <summary>层名（§3.1 闭集，如 `common` / `target` / `delivery.projectile` / `effect.damage`）。</summary>
        public string Layer { get; }

        /// <summary>wire 键名（层内唯一；被动层允许 `effects.stat` 这类带点路径）。</summary>
        public string Field { get; }

        /// <summary>中文名。</summary>
        public string Label { get; }

        /// <summary>控件类型。</summary>
        public ForgeControlKind Control { get; }

        /// <summary>数据层缺省值的字符串字面量；null = 无默认（必填或系统自动）。</summary>
        public string Default { get; }

        /// <summary>下限；null = 不适用。</summary>
        public float? Min { get; }

        /// <summary>上限；null = 不设上限 / 不适用。</summary>
        public float? Max { get; }

        /// <summary>显示单位（取 §4「范围」列后缀原文：米 / 秒 / %/秒 / °/秒 / 度 / 点 / 次 / 倍；无则 null）。</summary>
        public string Unit { get; }

        /// <summary>显示条件（§3.2 小语法）；null = 总是显示。</summary>
        public string VisibleWhen { get; }

        /// <summary>积分费率原文（「−」耗分 / 「+」产分 / 「免费」/「自动」/「待定(开放问题Qn)」）。</summary>
        public string ScoreRule { get; }

        /// <summary>下拉选项（Select 且无 CatalogRef 时非空；其它控件为空数组，不为 null）。</summary>
        public ForgeEnumOption[] EnumValues { get; }

        /// <summary>片 2 目录引用（如 `shape`）；非 null 时 EnumValues 可空。</summary>
        public string CatalogRef { get; }

        /// <summary>备注：自动值规则 / 互斥 / 红码 / 保留值 / 迁移登记。</summary>
        public string Notes { get; }
    }
}
